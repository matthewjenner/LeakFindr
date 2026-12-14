using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using LeakFindr.Core;
using LeakFindr.Core.Secrets;

namespace LeakFindr.Platform.Secrets;

/// <summary>
/// The provider's client certificate, in the Windows certificate store (current user), with its key in Windows' own
/// key storage marked non-exportable. After the one-time import the app can sign with the key but never read it.
/// </summary>
/// <remarks>
/// This is the approved exception to "load, use, zero": Windows TLS does not work with in-memory keys. During the
/// import, .NET's crypto classes hold short-lived copies of the key that cannot be zeroed from here.
/// </remarks>
public sealed class ClientCertificateStore
{
    private const string KeyBlob = "RSAPRIVATEBLOB";

    // Names the key, and marks the certificate (as its friendly name) so that it can be found again.
    private readonly string _name;

    public ClientCertificateStore(RunContext context) : this("LeakFindr." + context.Scope + ".client")
    {
    }

    /// <summary>For tests: a name of their own, so they cannot touch the app's certificate.</summary>
    internal ClientCertificateStore(string name) => _name = name;

    /// <summary>Imports a certificate and its RSA key, both PEM, replacing an earlier one.</summary>
    public void Import(string certificatePem, SecretBytes keyPem)
    {
        using X509Certificate2 certificate = ReadCertificate(certificatePem);
        using RSACng source = ReadKey(keyPem);
        if (!source.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(certificate.PublicKey.ExportSubjectPublicKeyInfo()))
            throw new ArgumentException("The private key does not belong to this certificate.", nameof(keyPem));

        Remove();
        try
        {
            using CngKey key = Persist(source);
            using var rsa = new RSACng(key);
            using X509Certificate2 bound = certificate.CopyWithPrivateKey(rsa);
            bound.FriendlyName = _name;
            using X509Store store = Open(OpenFlags.ReadWrite);
            store.Add(bound);
        }
        catch
        {
            Remove();
            throw;
        }
    }

    /// <summary>The certificate, usable for TLS, or null if none was imported. The caller disposes it.</summary>
    public X509Certificate2? Find()
    {
        using X509Store store = Open(OpenFlags.ReadOnly);
        X509Certificate2? found = null;
        foreach (X509Certificate2 certificate in store.Certificates)
        {
            if (found is null && certificate.FriendlyName == _name)
                found = certificate;
            else
                certificate.Dispose();
        }
        return found;
    }

    /// <summary>Deletes the certificate and its key. False if there was nothing to delete.</summary>
    public bool Remove()
    {
        bool removed = false;
        using (X509Store store = Open(OpenFlags.ReadWrite))
        {
            foreach (X509Certificate2 certificate in store.Certificates)
            {
                using (certificate)
                {
                    if (certificate.FriendlyName != _name)
                        continue;
                    store.Remove(certificate);
                    removed = true;
                }
            }
        }
        // Removing a certificate leaves its key behind.
        if (CngKey.Exists(_name))
        {
            using CngKey key = CngKey.Open(_name);
            key.Delete();
            removed = true;
        }
        return removed;
    }

    private CngKey Persist(RSACng source)
    {
        byte[] blob = source.Key.Export(new CngKeyBlobFormat(KeyBlob));
        try
        {
            var parameters = new CngKeyCreationParameters
            {
                ExportPolicy = CngExportPolicies.None,
                Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider,
            };
            parameters.Parameters.Add(new CngProperty(KeyBlob, blob, CngPropertyOptions.None));
            return CngKey.Create(CngAlgorithm.Rsa, _name, parameters);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
        }
    }

    // The underlying errors are dropped on purpose: they can quote what they failed to parse.
    private static X509Certificate2 ReadCertificate(string pem)
    {
        try
        {
            return X509Certificate2.CreateFromPem(pem);
        }
        catch (CryptographicException)
        {
            throw new ArgumentException("This is not a PEM certificate.", nameof(pem));
        }
    }

    private static RSACng ReadKey(SecretBytes pem)
    {
        char[] characters = GC.AllocateArray<char>(Encoding.UTF8.GetCharCount(pem.Span), pinned: true);
        var rsa = new RSACng();
        try
        {
            Encoding.UTF8.GetChars(pem.Span, characters);
            rsa.ImportFromPem(characters);
            return rsa;
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException)
        {
            rsa.Dispose();
            throw new ArgumentException("This is not an unencrypted RSA private key in PEM form.", nameof(pem));
        }
        finally
        {
            characters.AsSpan().Clear();
        }
    }

    private static X509Store Open(OpenFlags flags)
    {
        var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(flags);
        return store;
    }
}
