using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using LeakFindr.Core.Secrets;
using LeakFindr.Platform.Secrets;
using LeakFindr.Tests;

namespace LeakFindr.Platform.Tests;

/// <summary>Against the real Windows certificate store, with synthetic keys under a name of this test's own.</summary>
public sealed class ClientCertificateStoreTests : IDisposable
{
    private readonly string _name = "LeakFindr.Test." + Guid.NewGuid().ToString("N");
    private readonly ClientCertificateStore _store;

    public ClientCertificateStoreTests() => _store = new ClientCertificateStore(_name);

    public void Dispose() => _store.Remove();

    [Fact]
    public async Task AnImportedCertificateAuthenticatesButItsKeyCannotBeExported()
    {
        Import(Synthetic());

        using X509Certificate2? client = _store.Find();
        client.Should().NotBeNull();
        using RSA rsa = client!.GetRSAPrivateKey()!;
        ((Action)(() => rsa.ExportPkcs8PrivateKey())).Should().Throw<CryptographicException>();
        ((Action)(() => client.Export(X509ContentType.Pfx, "x"))).Should().Throw<CryptographicException>();
        (await SubjectSeenByServer(client)).Should().Be(client.Subject);
    }

    [Fact]
    public void RemoveDeletesTheCertificateAndItsKey()
    {
        Import(Synthetic());
        CngKey.Exists(_name).Should().BeTrue();

        _store.Remove().Should().BeTrue();
        CngKey.Exists(_name).Should().BeFalse();
        _store.Find().Should().BeNull();
        _store.Remove().Should().BeFalse();
    }

    [Fact]
    public void ImportingAgainReplacesTheFirst()
    {
        for (int i = 0; i < 2; i++)
        {
            (string Certificate, char[] Key) pair = Synthetic();
            Import(pair);
            using X509Certificate2 expected = X509Certificate2.CreateFromPem(pair.Certificate);
            using X509Certificate2 found = _store.Find()!;
            found.Thumbprint.Should().Be(expected.Thumbprint);
        }
    }

    [Fact]
    public void AKeyFromAnotherCertificateIsRefusedAndLeavesNothing()
    {
        ((Action)(() => Import((Synthetic().Certificate, Synthetic().Key)))).Should()
            .Throw<ArgumentException>().WithMessage("*does not belong*");
        CngKey.Exists(_name).Should().BeFalse();
    }

    [Fact]
    public void ErrorsDoNotQuoteTheKey() =>
        Canary.AssertAbsent(((Action)(() => Import((Synthetic().Certificate, Canary.Key.ToCharArray())))).Should()
            .Throw<ArgumentException>().Which.ToString());

    [Fact]
    public void AnEllipticCurveKeyIsRefusedClearly()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ((Action)(() => Import((Synthetic().Certificate, key.ExportPkcs8PrivateKeyPem().ToCharArray())))).Should()
            .Throw<ArgumentException>().WithMessage("*RSA*");
    }

    private void Import((string Certificate, char[] Key) pair)
    {
        using SecretBytes key = SecretBytes.TakeFrom(pair.Key);
        _store.Import(pair.Certificate, key);
    }

    private static (string Certificate, char[] Key) Synthetic()
    {
        using RSA key = RSA.Create(2048);
        using X509Certificate2 certificate = SelfSigned("CN=leakfindr-test-" + Guid.NewGuid().ToString("N"), key);
        return (certificate.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem().ToCharArray());
    }

    private static X509Certificate2 SelfSigned(string subject, RSA key) =>
        new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

    /// <summary>A mutual TLS round trip over loopback, through HttpClient as the provider is called.</summary>
    private static async Task<string?> SubjectSeenByServer(X509Certificate2 client)
    {
        CancellationToken stop = TestContext.Current.CancellationToken;
        using RSA serverKey = RSA.Create(2048);
        using X509Certificate2 selfSigned = SelfSigned("CN=localhost", serverKey);
        using X509Certificate2 server = X509CertificateLoader.LoadPkcs12(selfSigned.Export(X509ContentType.Pfx, "x"), "x");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        async Task<string?> Serve()
        {
            using TcpClient connection = await listener.AcceptTcpClientAsync(stop);
            await using var tls = new SslStream(connection.GetStream(), false, (_, c, _, _) => c is not null);
            await tls.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions { ServerCertificate = server, ClientCertificateRequired = true }, stop);
            _ = await tls.ReadAsync(new byte[4096], stop);
            await tls.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"u8.ToArray(), stop);
            return tls.RemoteCertificate?.Subject;
        }

        Task<string?> serving = Serve();
        using var handler = new SocketsHttpHandler();
        handler.SslOptions.LocalCertificateSelectionCallback = (_, _, _, _, _) => client;
        // Only here: the server is this test's own, with a certificate made a moment ago.
        handler.SslOptions.RemoteCertificateValidationCallback = (_, c, _, _) => c?.GetCertHashString() == server.GetCertHashString();
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        await http.GetStringAsync($"https://localhost:{((IPEndPoint)listener.LocalEndpoint).Port}/", stop);
        return await serving;
    }
}
