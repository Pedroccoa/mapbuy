using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ControleGastos.Web.Models;

namespace ControleGastos.Web.Services;

public sealed class EncryptedVaultEnvelope
{
    public int FormatVersion { get; set; } = 1;
    public string Kdf { get; set; } = "PBKDF2-SHA256";
    public int Iterations { get; set; } = VaultCryptoService.Pbkdf2Iterations;
    public string Cipher { get; set; } = "AES-256-GCM";
    public string Salt { get; set; } = "";
    public string Nonce { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Ciphertext { get; set; } = "";
}

public static class VaultCryptoService
{
    public const int Pbkdf2Iterations = 210_000;
    public const int SaltSize = 16;
    public const int KeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;

    private static readonly byte[] AadBytes =
        Encoding.UTF8.GetBytes("CGV1|AES-256-GCM|PBKDF2-SHA256|210000");

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public static EncryptedVaultEnvelope Encrypt(VaultState state, string password, byte[]? existingSalt = null)
    {
        (EncryptedVaultEnvelope envelope, byte[] key, _) = EncryptAndReturnKey(state, password, existingSalt);
        CryptographicOperations.ZeroMemory(key);
        return envelope;
    }

    internal static (EncryptedVaultEnvelope Envelope, byte[] DerivedKey, byte[] Salt) EncryptAndReturnKey(
        VaultState state, string password, byte[]? existingSalt = null)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 6)
        {
            throw new ArgumentException("A senha mestre deve ter pelo menos 6 caracteres.");
        }

        byte[] salt = existingSalt is { Length: SaltSize }
            ? (byte[])existingSalt.Clone()
            : RandomNumberGenerator.GetBytes(SaltSize);

        byte[] key = DeriveKey(password, salt, Pbkdf2Iterations);
        EncryptedVaultEnvelope envelope = EncryptWithKey(state, key, salt);
        return (envelope, key, salt);
    }

    internal static EncryptedVaultEnvelope EncryptWithKey(VaultState state, byte[] key, byte[] salt)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[TagSize];

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, AadBytes);

            return new EncryptedVaultEnvelope
            {
                FormatVersion = 1,
                Kdf = "PBKDF2-SHA256",
                Iterations = Pbkdf2Iterations,
                Cipher = "AES-256-GCM",
                Salt = Convert.ToBase64String(salt),
                Nonce = Convert.ToBase64String(nonce),
                Tag = Convert.ToBase64String(tag),
                Ciphertext = Convert.ToBase64String(ciphertext)
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static (VaultState State, byte[] Salt) Decrypt(EncryptedVaultEnvelope envelope, string password)
    {
        (VaultState state, byte[] salt, byte[] key) = DecryptAndReturnKey(envelope, password);
        CryptographicOperations.ZeroMemory(key);
        return (state, salt);
    }

    internal static (VaultState State, byte[] Salt, byte[] DerivedKey) DecryptAndReturnKey(EncryptedVaultEnvelope envelope, string password)
    {
        if (envelope is null || envelope.FormatVersion != 1 || envelope.Cipher != "AES-256-GCM")
        {
            throw new CryptographicException("Formato de cofre inválido ou não suportado.");
        }

        if (string.IsNullOrEmpty(password))
        {
            throw new CryptographicException("Senha não informada.");
        }

        byte[] salt = Convert.FromBase64String(envelope.Salt);
        byte[] nonce = Convert.FromBase64String(envelope.Nonce);
        byte[] tag = Convert.FromBase64String(envelope.Tag);
        byte[] ciphertext = Convert.FromBase64String(envelope.Ciphertext);

        if (salt.Length != SaltSize || nonce.Length != NonceSize || tag.Length != TagSize)
        {
            throw new CryptographicException("Metadados criptográficos inválidos.");
        }

        int iterations = envelope.Iterations >= 100_000 ? envelope.Iterations : Pbkdf2Iterations;
        byte[] key = DeriveKey(password, salt, iterations);
        byte[] plaintext = new byte[ciphertext.Length];

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, AadBytes);

            var state = JsonSerializer.Deserialize<VaultState>(plaintext, JsonOptions)
                ?? throw new CryptographicException("Conteúdo do cofre corrompido.");

            return (state, salt, key);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(key);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    internal static bool VerifyPasswordWithKey(string password, byte[] salt, byte[] expectedKey, int iterations = Pbkdf2Iterations)
    {
        byte[] candidate = DeriveKey(password, salt, iterations);
        try
        {
            return candidate.Length == expectedKey.Length && CryptographicOperations.FixedTimeEquals(candidate, expectedKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(candidate);
        }
    }

    internal static VaultState DecryptWithKey(EncryptedVaultEnvelope envelope, byte[] key)
    {
        if (!string.Equals(envelope.Cipher, "AES-256-GCM", StringComparison.Ordinal))
        {
            throw new CryptographicException("Formato de criptografia não suportado.");
        }

        byte[] nonce = Convert.FromBase64String(envelope.Nonce);
        byte[] tag = Convert.FromBase64String(envelope.Tag);
        byte[] ciphertext = Convert.FromBase64String(envelope.Ciphertext);

        if (nonce.Length != NonceSize || tag.Length != TagSize)
        {
            throw new CryptographicException("Metadados criptográficos inválidos.");
        }

        byte[] plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, AadBytes);
            return JsonSerializer.Deserialize<VaultState>(plaintext, JsonOptions)
                ?? throw new CryptographicException("Conteúdo do cofre corrompido.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static async Task SaveEncryptedFileAsync(string path, EncryptedVaultEnvelope envelope)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = path + ".tmp";
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(envelope, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        });

        await File.WriteAllBytesAsync(tempPath, bytes);
        if (File.Exists(path))
        {
            File.Copy(path, path + ".bak", overwrite: true);

            if (!string.IsNullOrEmpty(dir))
            {
                try
                {
                    string backupsDir = Path.Combine(dir, "backups");
                    Directory.CreateDirectory(backupsDir);
                    string dailyBackupPath = Path.Combine(backupsDir, $"vault-{DateTime.UtcNow:yyyy-MM-dd}.enc");
                    if (!File.Exists(dailyBackupPath))
                    {
                        File.Copy(path, dailyBackupPath, overwrite: false);
                    }

                    string[] oldFiles = Directory.GetFiles(backupsDir, "vault-*.enc")
                        .OrderByDescending(static f => f, StringComparer.Ordinal)
                        .Skip(15)
                        .ToArray();
                    foreach (string old in oldFiles)
                    {
                        File.Delete(old);
                    }
                }
                catch
                {
                    // Snapshot secundario nao deve bloquear a escrita atomica principal
                }
            }
        }
        File.Move(tempPath, path, overwrite: true);
    }

    public static async Task<EncryptedVaultEnvelope> LoadEncryptedFileAsync(string path)
    {
        byte[] bytes = await File.ReadAllBytesAsync(path);
        return ParseEnvelopeBytes(bytes);
    }

    public static EncryptedVaultEnvelope ParseEnvelopeBytes(byte[] bytes)
    {
        EncryptedVaultEnvelope? envelope = JsonSerializer.Deserialize<EncryptedVaultEnvelope>(bytes, JsonOptions);
        if (envelope is null || string.IsNullOrWhiteSpace(envelope.Ciphertext))
        {
            throw new CryptographicException("Arquivo de cofre inválido.");
        }
        return envelope;
    }

    private static byte[] DeriveKey(string password, byte[] salt, int iterations)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            KeySize);
    }
}
