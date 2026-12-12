using System.Security.Cryptography;
using System.Text;

namespace ExpenseTracker.Services;

public static class EncryptedBackupFile
{
    private static readonly byte[] Magic = "MMB1"u8.ToArray();
    private const int SaltLength = 16;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int KeyLength = 32;
    private const int Iterations = 600_000;

    public static byte[] Encrypt(string plaintext, string password)
    {
        ValidatePassword(password);

        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var key = DeriveKey(password, salt);
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagLength];

        using (var aes = new AesGcm(key, TagLength))
        {
            aes.Encrypt(nonce, plaintextBytes, ciphertext, tag, Magic);
        }

        using var output = new MemoryStream(Magic.Length + SaltLength + NonceLength + TagLength + ciphertext.Length);
        output.Write(Magic);
        output.Write(salt);
        output.Write(nonce);
        output.Write(tag);
        output.Write(ciphertext);
        CryptographicOperations.ZeroMemory(key);
        return output.ToArray();
    }

    public static string Decrypt(byte[] encrypted, string password)
    {
        ValidatePassword(password);
        var encryptedSpan = encrypted.AsSpan();
        var minimumLength = Magic.Length + SaltLength + NonceLength + TagLength;
        if (encryptedSpan.Length < minimumLength || !encryptedSpan[..Magic.Length].SequenceEqual(Magic))
            throw new InvalidDataException("This is not an encrypted Money Manager backup.");

        var offset = Magic.Length;
        var salt = encryptedSpan.Slice(offset, SaltLength).ToArray();
        offset += SaltLength;
        var nonce = encryptedSpan.Slice(offset, NonceLength).ToArray();
        offset += NonceLength;
        var tag = encryptedSpan.Slice(offset, TagLength).ToArray();
        offset += TagLength;
        var ciphertext = encryptedSpan[offset..].ToArray();
        var plaintext = new byte[ciphertext.Length];
        var key = DeriveKey(password, salt);

        try
        {
            using var aes = new AesGcm(key, TagLength);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, Magic);
            return Encoding.UTF8.GetString(plaintext);
        }
        catch (CryptographicException exception)
        {
            throw new InvalidDataException("The backup password is incorrect or the backup was modified.", exception);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static bool IsEncrypted(byte[] content) =>
        content.Length >= Magic.Length && content[..Magic.Length].SequenceEqual(Magic);

    private static byte[] DeriveKey(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeyLength);

    private static void ValidatePassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 128)
            throw new InvalidOperationException("Backup passwords must be 12-128 characters.");
    }
}
