using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace PandaWOW.Launcher.Security;

public sealed class CredentialProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private static readonly byte[] Salt = "Heisenberg"u8.ToArray();

    private readonly byte[] _key;

    public CredentialProtector()
    {
        _key = SHA256.HashData(
            Encoding.UTF8.GetBytes($"{GetMachineSeed()}:{Encoding.UTF8.GetString(Salt)}"));
    }

    public string Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext))
        {
            return plaintext;
        }

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plainBytes, cipher, tag);

        var payload = new byte[NonceSize + cipher.Length + TagSize];
        Buffer.BlockCopy(nonce, 0, payload, 0, NonceSize);
        Buffer.BlockCopy(cipher, 0, payload, NonceSize, cipher.Length);
        Buffer.BlockCopy(tag, 0, payload, NonceSize + cipher.Length, TagSize);
        return Convert.ToBase64String(payload);
    }

    public string Unprotect(string ciphertext)
    {
        if (string.IsNullOrEmpty(ciphertext))
        {
            return ciphertext;
        }

        var payload = Convert.FromBase64String(ciphertext);
        if (payload.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Invalid credential payload.");
        }

        var cipherLength = payload.Length - NonceSize - TagSize;
        var plain = new byte[cipherLength];
        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(
            payload.AsSpan(0, NonceSize),
            payload.AsSpan(NonceSize, cipherLength),
            payload.AsSpan(NonceSize + cipherLength, TagSize),
            plain);
        return Encoding.UTF8.GetString(plain);
    }

    public bool TryUnprotect(string ciphertext, out string plaintext)
    {
        try
        {
            plaintext = Unprotect(ciphertext);
            return true;
        }
        catch (CryptographicException)
        {
            plaintext = string.Empty;
            return false;
        }
        catch (FormatException)
        {
            plaintext = string.Empty;
            return false;
        }
    }

    private static string GetMachineSeed()
    {
        if (OperatingSystem.IsLinux())
        {
            const string machineIdPath = "/etc/machine-id";
            if (File.Exists(machineIdPath))
            {
                return File.ReadAllText(machineIdPath).Trim();
            }
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Cryptography");
                if (key?.GetValue("MachineGuid") is string machineGuid
                    && !string.IsNullOrWhiteSpace(machineGuid))
                {
                    return machineGuid;
                }
            }
            catch (Exception)
            {
                // Fall back below.
            }
        }

        return $"{Environment.MachineName}:{Environment.UserName}";
    }
}
