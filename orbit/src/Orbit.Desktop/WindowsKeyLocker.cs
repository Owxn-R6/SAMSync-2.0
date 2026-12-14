// Locks customer keys with Windows itself (DPAPI): only this Windows user, on this PC, can unlock them.
// In Azure this is swapped for one that uses Key Vault. Nothing else has to change: OrbitStore only knows IKeyLocker.
// It also means a saved file copied to another PC is useless for its keys: they have to be pasted in again there
using System;
using System.Security.Cryptography;
using System.Text;

public class WindowsKeyLocker : IKeyLocker
{
    // CAREFUL: part of the lock. Change this and every saved key has to be pasted in again
    static readonly byte[] Label = Encoding.ASCII.GetBytes("ORBIT customer connection v1");
    public string Lock(string secret) { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), Label, DataProtectionScope.CurrentUser)); }
    public string Unlock(string locked) { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(locked), Label, DataProtectionScope.CurrentUser)); }
}