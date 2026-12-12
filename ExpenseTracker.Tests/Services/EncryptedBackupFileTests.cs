using System.Text;
using ExpenseTracker.Services;

namespace ExpenseTracker.Tests.Services;

public sealed class EncryptedBackupFileTests
{
    [Fact]
    public void EncryptDecrypt_RoundTripsAndDoesNotExposePlaintext()
    {
        const string password = "correct horse battery staple";
        const string plaintext = "{\"transactions\":[{\"amount\":125.50}]}";

        var encrypted = EncryptedBackupFile.Encrypt(plaintext, password);

        Assert.True(EncryptedBackupFile.IsEncrypted(encrypted));
        Assert.DoesNotContain(plaintext, Encoding.UTF8.GetString(encrypted));
        Assert.Equal(plaintext, EncryptedBackupFile.Decrypt(encrypted, password));
    }

    [Fact]
    public void Decrypt_RejectsWrongPassword()
    {
        var encrypted = EncryptedBackupFile.Encrypt("sensitive financial data", "correct horse battery staple");

        Assert.Throws<InvalidDataException>(() => EncryptedBackupFile.Decrypt(encrypted, "wrong password"));
    }

    [Fact]
    public void Encrypt_RejectsShortPassword()
    {
        Assert.Throws<InvalidOperationException>(() => EncryptedBackupFile.Encrypt("data", "short"));
    }
}
