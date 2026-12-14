// Locks customer keys with a secret kept in Azure's app settings. For the free development setup, which has no Key Vault.
// CAREFUL: made-up customers only. Real ones use Key Vault (KeyVaultLocker.cs), where the secret can't be copied and every unlock is recorded
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

public class SecretKeyLocker : IKeyLocker
{
    const string Mark = "sk1.";
    readonly byte[] key;

    // secret: ORBIT_LOCK_KEY, 32 random bytes as base64. Losing it means every customer's key has to be pasted in again
    public SecretKeyLocker(string secret)
    {
        try { key = Convert.FromBase64String(secret.Trim()); } catch (FormatException) { key = new byte[0]; }
        if (key.Length != 32) throw new InvalidOperationException("ORBIT_LOCK_KEY must be 32 random bytes, as base64");
    }

    public string Lock(string secret)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(12), text = Encoding.UTF8.GetBytes(secret), all = new byte[12 + 16 + text.Length];
        nonce.CopyTo(all, 0);
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, text, all.AsSpan(28), all.AsSpan(12, 16));
        return Mark + Convert.ToBase64String(all);
    }

    public string Unlock(string locked)
    {
        byte[] all = locked.StartsWith(Mark, StringComparison.Ordinal) ? Convert.FromBase64String(locked.Substring(Mark.Length)) : new byte[0];
        if (all.Length < 28) throw new InvalidDataException();
        var text = new byte[all.Length - 28];
        using (var aes = new AesGcm(key, 16)) aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), text);   // also refuses if anything has been changed
        return Encoding.UTF8.GetString(text);
    }
}
