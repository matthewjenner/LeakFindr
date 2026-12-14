using System.Security.Cryptography;
using System.Text.Json;
using LeakFindr.Core;
using LeakFindr.Core.Data;
using LeakFindr.Core.Secrets;
using LeakFindr.Core.Services;
using LeakFindr.Platform.Plaid;

namespace LeakFindr.Platform.Data;

/// <summary>
/// All bank data in one file, encrypted with AES-256-GCM. The key is random and lives in the credential store.
/// Layout: format (1 byte), nonce (12), tag (16), ciphertext.
/// </summary>
public sealed class EncryptedDataStore(RunContext context, DataFolder folder, ISecretStore secrets) : IDataStore
{
    internal const string FileName = "data.bin";

    private const byte Format = 1;
    private const int KeyLength = 32;
    private const int HeaderLength = 1 + NonceLength + TagLength;
    private const int NonceLength = 12;
    private const int TagLength = 16;

    public AppData Load()
    {
        byte[]? file = folder.Read(FileName);
        if (file is null)
            return AppData.Empty;
        if (file.Length < HeaderLength || file[0] != Format)
            throw Unreadable();
        // Never a new key here: that would make the existing file unreadable for good.
        using SecretBytes key = secrets.Read(SecretNames.DataKey)
            ?? throw new LeakFindrException("The key to LeakFindr's data is missing from the credential store, so the data cannot be read.");
        byte[] plain = GC.AllocateArray<byte>(file.Length - HeaderLength, pinned: true);
        try
        {
            using var aes = new AesGcm(key.Span, TagLength);
            aes.Decrypt(
                file.AsSpan(1, NonceLength), file.AsSpan(HeaderLength), file.AsSpan(1 + NonceLength, TagLength), plain, AssociatedData());
            return JsonSerializer.Deserialize<AppData>(plain) ?? throw Unreadable();
        }
        catch (Exception e) when (e is CryptographicException or JsonException)
        {
            throw Unreadable();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public void Save(AppData data)
    {
        using SecretBytes key = KeyForSaving();
        using var plain = new SensitiveBuffer();
        using (var json = new Utf8JsonWriter(plain))
            JsonSerializer.Serialize(json, data);

        byte[] file = new byte[HeaderLength + plain.Written.Length];
        file[0] = Format;
        // A fresh random nonce for every save: never the same one twice with one key.
        RandomNumberGenerator.Fill(file.AsSpan(1, NonceLength));
        using (var aes = new AesGcm(key.Span, TagLength))
            aes.Encrypt(
                file.AsSpan(1, NonceLength), plain.Written.Span, file.AsSpan(HeaderLength), file.AsSpan(1 + NonceLength, TagLength), AssociatedData());
        folder.Replace(FileName, file);
    }

    public void Delete() => folder.Delete(FileName);

    private SecretBytes KeyForSaving()
    {
        if (secrets.Read(SecretNames.DataKey) is { } existing)
            return existing;
        if (folder.Read(FileName) is not null)
            throw new LeakFindrException("The key to LeakFindr's data is missing from the credential store. The existing data was left alone.");
        SecretBytes key = SecretBytes.Random(KeyLength);
        secrets.Write(SecretNames.DataKey, key);
        return key;
    }

    // Ties a file to its scope and format, so that a sandbox file cannot pass for a live one.
    private byte[] AssociatedData() => [Format, (byte)context.Mode];

    private static LeakFindrException Unreadable() =>
        new("LeakFindr's data file is damaged or was changed, so it was not used.");
}
