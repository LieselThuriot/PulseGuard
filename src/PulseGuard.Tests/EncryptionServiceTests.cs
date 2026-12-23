using Microsoft.Extensions.Options;
using PulseGuard.Services;
using System.Security.Cryptography;
using System.Text;

namespace PulseGuard.Tests;

public sealed class EncryptionServiceTests
{
    private static EncryptionService CreateService(string password = "super-secret-password", int iterations = 1000)
        => new(Options.Create(new EncryptionOptions
        {
            Password = password,
            Iterations = iterations
        }));

    [Fact]
    public static void EncryptionOptions_HasExpectedDefaults()
    {
        EncryptionOptions options = new();

        Assert.Equal(32, options.SaltSize);
        Assert.Equal(12, options.NonceSize);
        Assert.Equal(16, options.TagSize);
        Assert.Equal(32, options.KeySize);
        Assert.Equal(600000, options.Iterations);
        Assert.Equal("", options.Password);
    }

    [Theory]
    [InlineData("hello world")]
    [InlineData("")]
    [InlineData("   \t\r\n  ")]
    [InlineData("héllo 🌍 日本語 — Ελληνικά")]
    [InlineData("line1\nline2\n{\"secret\":\"p@ss:w0rd!#%&*()+=\"}")]
    public static void EncryptAndDecrypt_RoundTripsPlaintext(string plaintext)
    {
        EncryptionService service = CreateService();

        string encrypted = service.Encrypt(plaintext);
        string decrypted = service.Decrypt(encrypted);

        Assert.Equal(plaintext, decrypted);
    }

    [Fact]
    public static void EncryptAndDecrypt_RoundTripsLongPlaintext_WithDefaultIterations()
    {
        EncryptionService service = new(Options.Create(new EncryptionOptions
        {
            Password = "default-iterations-password"
        }));
        string plaintext = new('A', 4096);

        string encrypted = service.Encrypt(plaintext);
        string decrypted = service.Decrypt(encrypted);

        Assert.Equal(plaintext, decrypted);
    }

    [Fact]
    public static void Encrypt_ProducesDifferentCiphertexts_ForIdenticalPlaintext()
    {
        EncryptionService service = CreateService();
        const string plaintext = "identical-secret-value";

        string first = service.Encrypt(plaintext);
        string second = service.Encrypt(plaintext);

        Assert.NotEqual(first, second);
        Assert.Equal(plaintext, service.Decrypt(first));
        Assert.Equal(plaintext, service.Decrypt(second));
    }

    [Fact]
    public static void Encrypt_OutputLengthMatchesSaltNonceTagAndUtf8Plaintext()
    {
        EncryptionOptions options = new()
        {
            Password = "layout-check-password",
            Iterations = 1000
        };
        EncryptionService service = new(Options.Create(options));
        const string plaintext = "héllo 🌍";

        string encrypted = service.Encrypt(plaintext);
        byte[] raw = Convert.FromBase64String(encrypted);

        int expectedLength = options.SaltSize + options.NonceSize + options.TagSize + Encoding.UTF8.GetByteCount(plaintext);
        Assert.Equal(expectedLength, raw.Length);
    }

    [Fact]
    public static void Decrypt_ThrowsCryptographicException_WhenPasswordDoesNotMatch()
    {
        EncryptionService encryptor = CreateService("password-one");
        EncryptionService decryptor = CreateService("password-two");

        string encrypted = encryptor.Encrypt("sensitive-data");

        Assert.ThrowsAny<CryptographicException>(() => decryptor.Decrypt(encrypted));
    }

    [Theory]
    [InlineData(0)]   // salt
    [InlineData(32)]  // nonce
    [InlineData(44)]  // tag
    [InlineData(60)]  // ciphertext
    public static void Decrypt_ThrowsCryptographicException_WhenPayloadByteIsTampered(int byteIndexToFlip)
    {
        EncryptionService service = CreateService();
        string encrypted = service.Encrypt("tamper-detection-payload");
        byte[] raw = Convert.FromBase64String(encrypted);

        raw[byteIndexToFlip] ^= 0xFF;
        string tampered = Convert.ToBase64String(raw);

        Assert.ThrowsAny<CryptographicException>(() => service.Decrypt(tampered));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(59)]
    public static void Decrypt_ThrowsCryptographicException_WhenPayloadIsShorterThanMinimumLength(int payloadLength)
    {
        EncryptionService service = CreateService();
        string shortBase64 = Convert.ToBase64String(new byte[payloadLength]);

        CryptographicException ex = Assert.Throws<CryptographicException>(() => service.Decrypt(shortBase64));
        Assert.Equal("Invalid ciphertext length.", ex.Message);
    }

    [Fact]
    public static void Decrypt_ThrowsFormatException_WhenInputIsNotValidBase64()
    {
        EncryptionService service = CreateService();

        Assert.Throws<FormatException>(() => service.Decrypt("not-valid-base64!!!"));
    }

    [Fact]
    public static void Encrypt_ThrowsArgumentNullException_WhenPlaintextIsNull()
    {
        EncryptionService service = CreateService();

        Assert.Throws<ArgumentNullException>(() => service.Encrypt(null!));
    }

    [Fact]
    public static void Decrypt_ThrowsArgumentNullException_WhenEncryptedValueIsNull()
    {
        EncryptionService service = CreateService();

        Assert.Throws<ArgumentNullException>(() => service.Decrypt(null!));
    }
}
