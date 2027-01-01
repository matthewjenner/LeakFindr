using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace LeakFindr.Launcher;

/// <summary>
/// A Windows AppContainer without any capability. A program in it has no network, and can open only what Windows gives
/// every such program and the folders allowed here. Nothing outside this file knows how that works.
/// </summary>
/// <param name="name">Names the container. The same name is always the same container, with the same access.</param>
internal sealed partial class MailSandbox(string name)
{
    private const int AlreadyExists = unchecked((int)0x800700B7);
    private const nint SecurityCapabilities = 0x20009;
    private const uint ExtendedStartupInfo = 0x80000;

    // Not through links: what they lead to was not chosen.
    private static readonly EnumerationOptions Everything = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    private readonly Lazy<SecurityIdentifier> _identity = new(() => IdentityOf(name));

    /// <summary>Lets the sandbox read a folder, and change it if asked. Repeating it covers files that were moved in since.</summary>
    /// <remarks>Windows passes the access on, except to files that are cut off from their folder's rights. Moving a file can do that.</remarks>
    public void Allow(string folder, bool change = false)
    {
        var directory = new DirectoryInfo(folder);
        DirectorySecurity access = directory.GetAccessControl(AccessControlSections.Access);
        FileSystemRights rights = change ? FileSystemRights.Modify : FileSystemRights.ReadAndExecute;
        access.SetAccessRule(RuleFor(rights));
        directory.SetAccessControl(access);
        foreach (FileSystemInfo item in directory.EnumerateFileSystemInfos("*", Everything))
        {
            try
            {
                ChangeIfCutOff(item, rights, allow: true);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                // One such file must not stop the others. The mail program counts what it cannot read.
            }
        }
    }

    /// <summary>Lets the sandbox read one file, or no longer.</summary>
    public void AllowFile(string path, bool read)
    {
        var file = new FileInfo(path);
        FileSecurity access = file.GetAccessControl(AccessControlSections.Access);
        var rule = new FileSystemAccessRule(_identity.Value, FileSystemRights.Read, AccessControlType.Allow);
        if (read)
            access.SetAccessRule(rule);
        else
            access.RemoveAccessRuleAll(rule);
        file.SetAccessControl(access);
    }

    /// <summary>Takes back what <see cref="Allow"/> gave.</summary>
    public void Withdraw(string folder)
    {
        var directory = new DirectoryInfo(folder);
        DirectorySecurity access = directory.GetAccessControl(AccessControlSections.Access);
        access.RemoveAccessRuleAll(RuleFor(FileSystemRights.ReadAndExecute));
        directory.SetAccessControl(access);
        foreach (FileSystemInfo item in directory.EnumerateFileSystemInfos("*", Everything))
            ChangeIfCutOff(item, FileSystemRights.ReadAndExecute, allow: false);
    }

    /// <summary>Starts a program in the sandbox. It inherits no handles.</summary>
    /// <param name="arguments">A Windows path cannot hold a quote, so quoting each of them is enough.</param>
    /// <exception cref="Win32Exception">Windows could not start it. It is never started without the sandbox instead.</exception>
    public unsafe Process Start(string program, params string[] arguments)
    {
        if (arguments.Any(a => a.Contains('"') || a.EndsWith('\\')))
            throw new ArgumentException("This cannot be passed on safely.", nameof(arguments));
        byte[] identity = new byte[_identity.Value.BinaryLength];
        _identity.Value.GetBinaryForm(identity, 0);
        nint size = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref size);
        byte[] attributes = new byte[size];
        // Ends in a zero: Windows may write to it.
        char[] line = (string.Join(' ', arguments.Prepend(program).Select(a => $"\"{a}\"")) + '\0').ToCharArray();
        fixed (byte* sid = identity, list = attributes)
        fixed (char* text = line)
        {
            var capabilities = new Capabilities { Identity = (nint)sid };
            Check(InitializeProcThreadAttributeList((nint)list, 1, 0, ref size));
            try
            {
                Check(UpdateProcThreadAttribute((nint)list, 0, SecurityCapabilities, (nint)(&capabilities), sizeof(Capabilities), 0, 0));
                var startup = new StartupInfo { Size = sizeof(StartupInfo), Attributes = (nint)list };
                Check(CreateProcessW(program, text, 0, 0, false, ExtendedStartupInfo, 0, Path.GetDirectoryName(program), ref startup, out ProcessInfo started));
                try
                {
                    // Our handle keeps the number from being given to another process meanwhile.
                    var process = Process.GetProcessById(started.Id);
                    _ = process.SafeHandle;
                    return process;
                }
                finally
                {
                    CloseHandle(started.Thread);
                    CloseHandle(started.Process);
                }
            }
            finally
            {
                DeleteProcThreadAttributeList((nint)list);
            }
        }
    }

    /// <summary>Removes the container from Windows. Only the tests need it.</summary>
    internal void Remove() => Marshal.ThrowExceptionForHR(DeleteAppContainerProfile(name));

    /// <summary>Gives or takes only the sandbox's own right. The file stays cut off, so nobody else gets in.</summary>
    private void ChangeIfCutOff(FileSystemInfo item, FileSystemRights rights, bool allow)
    {
        FileSystemSecurity access = item is DirectoryInfo folder
            ? folder.GetAccessControl(AccessControlSections.Access)
            : ((FileInfo)item).GetAccessControl(AccessControlSections.Access);
        if (!access.AreAccessRulesProtected || Has(access) == allow)
            return;
        FileSystemAccessRule rule = item is DirectoryInfo ? RuleFor(rights) : new(_identity.Value, rights, AccessControlType.Allow);
        if (allow)
            access.SetAccessRule(rule);
        else
            access.RemoveAccessRuleAll(rule);
        if (item is DirectoryInfo changed)
            changed.SetAccessControl((DirectorySecurity)access);
        else
            ((FileInfo)item).SetAccessControl((FileSecurity)access);
    }

    private bool Has(FileSystemSecurity access) =>
        access.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().Any(r => r.IdentityReference.Equals(_identity.Value));

    private FileSystemAccessRule RuleFor(FileSystemRights rights) => new(
        _identity.Value, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);

    private static SecurityIdentifier IdentityOf(string name)
    {
        int result = CreateAppContainerProfile(name, name, name, 0, 0, out nint sid);
        if (result == AlreadyExists)
            result = DeriveAppContainerSidFromAppContainerName(name, out sid);
        Marshal.ThrowExceptionForHR(result);
        try
        {
            return new SecurityIdentifier(sid);
        }
        finally
        {
            FreeSid(sid);
        }
    }

    private static void Check(bool succeeded)
    {
        if (!succeeded)
            throw new Win32Exception();
    }

    /// <summary>SECURITY_CAPABILITIES. The list of capabilities stays empty: network access would be one.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Capabilities
    {
        public nint Identity;
        public nint List;
        public uint Count;
        public uint Reserved;
    }

    /// <summary>STARTUPINFOEXW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedLength;
        public nint ReservedBytes, Input, Output, Error;
        public nint Attributes;
    }

    /// <summary>PROCESS_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public nint Process, Thread;
        public int Id, ThreadId;
    }

    [LibraryImport("userenv", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CreateAppContainerProfile(string name, string displayName, string description, nint capabilities, uint count, out nint sid);

    [LibraryImport("userenv", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int DeriveAppContainerSidFromAppContainerName(string name, out nint sid);

    [LibraryImport("userenv", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int DeleteAppContainerProfile(string name);

    [LibraryImport("advapi32")]
    private static partial nint FreeSid(nint sid);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nint size, nint previous, nint returned);

    [LibraryImport("kernel32")]
    private static partial void DeleteProcThreadAttributeList(nint list);

    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CreateProcessW(string program, char* line, nint processSecurity, nint threadSecurity,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, nint environment, string? folder, ref StartupInfo startup, out ProcessInfo started);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
