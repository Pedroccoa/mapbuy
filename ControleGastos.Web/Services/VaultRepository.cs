using System.Security.Cryptography;
using ControleGastos.Web.Models;

namespace ControleGastos.Web.Services;

public sealed class VaultRepository
{
    private readonly string _vaultFilePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private VaultState? _unlockedState;
    private byte[]? _activeSalt;
    private byte[]? _activeKey;

    public VaultRepository(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _vaultFilePath = Path.Combine(dataDirectory, "vault.enc");
    }

    public string VaultFilePath => _vaultFilePath;

    public bool VaultExists() => File.Exists(_vaultFilePath);

    public bool HasRollingBackup() => File.Exists(_vaultFilePath + ".bak");

    public bool IsUnlocked() => _unlockedState is not null && _activeKey is not null && _activeSalt is not null;

    public bool IsTelegramKeepAliveEnabled() => _unlockedState?.Telegram is { Enabled: true, KeepSessionActive: true };

    public async Task SetupNewVaultAsync(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
        {
            throw new ArgumentException("A senha mestre deve ter pelo menos 6 caracteres.");
        }

        await _gate.WaitAsync();
        try
        {
            if (File.Exists(_vaultFilePath))
            {
                throw new InvalidOperationException("Já existe um cofre criado. Use a senha para desbloquear.");
            }

            VaultState freshState = FinanceEngine.CreateDefaultState();
            (EncryptedVaultEnvelope envelope, byte[] key, byte[] salt) = VaultCryptoService.EncryptAndReturnKey(freshState, password);
            await VaultCryptoService.SaveEncryptedFileAsync(_vaultFilePath, envelope);

            _unlockedState = freshState;
            _activeSalt = salt;
            _activeKey = key;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UnlockAsync(string password)
    {
        await _gate.WaitAsync();
        try
        {
            if (!File.Exists(_vaultFilePath))
            {
                throw new InvalidOperationException("Nenhum cofre encontrado. Crie uma senha mestre primeiro.");
            }

            EncryptedVaultEnvelope envelope = await VaultCryptoService.LoadEncryptedFileAsync(_vaultFilePath);
            (VaultState state, byte[] salt, byte[] key) = VaultCryptoService.DecryptAndReturnKey(envelope, password);
            FinanceEngine.EnsureStateIntegrity(state);

            _unlockedState = state;
            _activeSalt = salt;
            _activeKey = key;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Lock()
    {
        _gate.Wait();
        try
        {
            ClearUnlockedMemory();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ChangePasswordAsync(string currentPassword, string newPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
        {
            throw new ArgumentException("A nova senha deve ter pelo menos 6 caracteres.");
        }

        await _gate.WaitAsync();
        try
        {
            if (_unlockedState is null || _activeKey is null || _activeSalt is null)
            {
                throw new UnauthorizedAccessException("O cofre está bloqueado.");
            }

            if (!VaultCryptoService.VerifyPasswordWithKey(currentPassword, _activeSalt, _activeKey))
            {
                throw new CryptographicException("A senha atual está incorreta.");
            }

            // Gera um novo salt aleatório ao trocar a senha
            (EncryptedVaultEnvelope envelope, byte[] newKey, byte[] newSalt) = VaultCryptoService.EncryptAndReturnKey(_unlockedState, newPassword, existingSalt: null);
            await VaultCryptoService.SaveEncryptedFileAsync(_vaultFilePath, envelope);

            if (_activeSalt is not null) CryptographicOperations.ZeroMemory(_activeSalt);
            if (_activeKey is not null) CryptographicOperations.ZeroMemory(_activeKey);
            _activeSalt = newSalt;
            _activeKey = newKey;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<T> ReadAsync<T>(Func<VaultState, T> reader)
    {
        await _gate.WaitAsync();
        try
        {
            if (_unlockedState is null)
            {
                throw new UnauthorizedAccessException("O cofre está bloqueado.");
            }
            return reader(_unlockedState);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<T> MutateAsync<T>(Func<VaultState, T> mutator)
    {
        await _gate.WaitAsync();
        try
        {
            if (_unlockedState is null || _activeKey is null || _activeSalt is null)
            {
                throw new UnauthorizedAccessException("O cofre está bloqueado.");
            }

            // Trabalha em uma cópia serializada para não corromper o estado em memória se a validação falhar
            byte[] snapshotBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(_unlockedState, VaultCryptoService.JsonOptions);
            VaultState candidate;
            try
            {
                candidate = System.Text.Json.JsonSerializer.Deserialize<VaultState>(snapshotBytes, VaultCryptoService.JsonOptions)!;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(snapshotBytes);
            }

            T result = mutator(candidate);
            FinanceEngine.EnsureStateIntegrity(candidate);

            EncryptedVaultEnvelope envelope = VaultCryptoService.EncryptWithKey(candidate, _activeKey, _activeSalt);
            await VaultCryptoService.SaveEncryptedFileAsync(_vaultFilePath, envelope);

            _unlockedState = candidate;
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<byte[]> GetRawEncryptedBytesAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_unlockedState is null || !File.Exists(_vaultFilePath))
            {
                throw new UnauthorizedAccessException("O cofre está bloqueado.");
            }
            return await File.ReadAllBytesAsync(_vaultFilePath);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RestoreEncryptedVaultAsync(byte[] envelopeBytes, string backupPassword)
    {
        await _gate.WaitAsync();
        try
        {
            if (_unlockedState is null || _activeKey is null || _activeSalt is null)
            {
                throw new UnauthorizedAccessException("O cofre está bloqueado.");
            }

            EncryptedVaultEnvelope incoming = VaultCryptoService.ParseEnvelopeBytes(envelopeBytes);
            (VaultState restoredState, _) = VaultCryptoService.Decrypt(incoming, backupPassword);
            FinanceEngine.EnsureStateIntegrity(restoredState);

            // Re-criptografa com a chave ativa da sessão atual
            EncryptedVaultEnvelope reEncrypted = VaultCryptoService.EncryptWithKey(restoredState, _activeKey, _activeSalt);
            await VaultCryptoService.SaveEncryptedFileAsync(_vaultFilePath, reEncrypted);

            _unlockedState = restoredState;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RollbackToLastBackupAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_unlockedState is null || _activeKey is null || _activeSalt is null)
            {
                throw new UnauthorizedAccessException("O cofre está bloqueado.");
            }

            string bakPath = _vaultFilePath + ".bak";
            if (!File.Exists(bakPath))
            {
                throw new InvalidOperationException("Nenhuma alteração anterior disponível para desfazer.");
            }

            EncryptedVaultEnvelope bakEnv = await VaultCryptoService.LoadEncryptedFileAsync(bakPath);
            VaultState restoredState;
            try
            {
                restoredState = VaultCryptoService.DecryptWithKey(bakEnv, _activeKey);
            }
            catch (CryptographicException)
            {
                throw new CryptographicException("O backup anterior foi salvo com outra senha mestre. Use 'Restaurar (.enc)'.");
            }

            FinanceEngine.EnsureStateIntegrity(restoredState);
            EncryptedVaultEnvelope reEncrypted = VaultCryptoService.EncryptWithKey(restoredState, _activeKey, _activeSalt);
            await VaultCryptoService.SaveEncryptedFileAsync(_vaultFilePath, reEncrypted);

            _unlockedState = restoredState;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void ClearUnlockedMemory()
    {
        _unlockedState = null;
        if (_activeSalt is not null)
        {
            CryptographicOperations.ZeroMemory(_activeSalt);
            _activeSalt = null;
        }
        if (_activeKey is not null)
        {
            CryptographicOperations.ZeroMemory(_activeKey);
            _activeKey = null;
        }
    }
}
