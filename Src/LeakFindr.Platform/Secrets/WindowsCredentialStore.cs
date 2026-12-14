using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using LeakFindr.Core;
using LeakFindr.Core.Secrets;

namespace LeakFindr.Platform.Secrets;

/// <summary>
/// Secrets in Windows Credential Manager, as generic credentials named <c>LeakFindr/sandbox/...</c> or
/// <c>LeakFindr/live/...</c>. They are encrypted for this Windows user and do not roam to other machines.
/// </summary>
public sealed unsafe partial class WindowsCredentialStore : ISecretStore
{
    /// <summary>What Windows allows in one credential (CRED_MAX_CREDENTIAL_BLOB_SIZE).</summary>
    public const int MaxSecretLength = 5 * 512;

    private const uint Generic = 1;
    private const uint PersistLocalMachine = 2;
    private const int NotFound = 1168;

    private readonly string _prefix;

    public WindowsCredentialStore(RunContext context) : this("LeakFindr/" + context.Scope + "/")
    {
    }

    /// <summary>For tests: a prefix of their own, so they cannot touch the app's secrets.</summary>
    internal WindowsCredentialStore(string prefix) => _prefix = prefix;

    public void Write(SecretName name, SecretBytes secret)
    {
        if (secret.Length > MaxSecretLength)
            throw new ArgumentException($"A secret can be at most {MaxSecretLength} bytes.", nameof(secret));
        fixed (char* target = _prefix + name.Value)
        fixed (char* user = "LeakFindr")
        fixed (byte* blob = secret.Span)
        {
            var credential = new Credential
            {
                Type = Generic,
                TargetName = target,
                UserName = user,
                Persist = PersistLocalMachine,
                BlobSize = (uint)secret.Length,
                Blob = blob,
            };
            if (!CredWrite(&credential, 0))
                throw Failed("write to");
        }
    }

    public SecretBytes? Read(SecretName name)
    {
        if (!CredRead(_prefix + name.Value, Generic, 0, out Credential* credential))
            return Marshal.GetLastPInvokeError() == NotFound ? null : throw Failed("read from");
        try
        {
            return SecretBytes.CopyFrom(BlobOf(credential));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(BlobOf(credential));
            CredFree(credential);
        }
    }

    public bool Delete(SecretName name)
    {
        if (CredDelete(_prefix + name.Value, Generic, 0))
            return true;
        return Marshal.GetLastPInvokeError() == NotFound ? false : throw Failed("delete from");
    }

    public IReadOnlyList<SecretName> List()
    {
        if (!CredEnumerate(_prefix + "*", 0, out uint count, out Credential** credentials))
            return Marshal.GetLastPInvokeError() == NotFound ? [] : throw Failed("list");
        try
        {
            // Windows hands over the values as well: gone before anything else happens.
            for (uint i = 0; i < count; i++)
                CryptographicOperations.ZeroMemory(BlobOf(credentials[i]));

            var names = new List<SecretName>();
            for (uint i = 0; i < count; i++)
            {
                string target = new(credentials[i]->TargetName);
                if (credentials[i]->Type == Generic && target.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase))
                    names.Add(new SecretName(target[_prefix.Length..]));
            }
            return names;
        }
        finally
        {
            CredFree(credentials);
        }
    }

    private static Span<byte> BlobOf(Credential* credential) => new(credential->Blob, (int)credential->BlobSize);

    private static InvalidOperationException Failed(string doing)
    {
        int error = Marshal.GetLastPInvokeError();
        return new($"Could not {doing} Windows Credential Manager: {new Win32Exception(error).Message}");
    }

    // CREDENTIALW
    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public char* TargetName;
        public char* Comment;
        // FILETIME: two 32-bit halves, so that 32-bit layouts match too.
        public uint LastWrittenLow;
        public uint LastWrittenHigh;
        public uint BlobSize;
        public byte* Blob;
        public uint Persist;
        public uint AttributeCount;
        public void* Attributes;
        public char* TargetAlias;
        public char* UserName;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredWrite(Credential* credential, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredRead(string target, uint type, uint flags, out Credential* credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDelete(string target, uint type, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredEnumerateW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredEnumerate(string filter, uint flags, out uint count, out Credential** credentials);

    [LibraryImport("advapi32.dll")]
    private static partial void CredFree(void* buffer);
}
