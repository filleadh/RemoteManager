using System;
using System.Security.Cryptography;
using System.Text;

namespace RemoteManager.Services
{
    /// <summary>
    /// Passwords are encrypted with Windows DPAPI scoped to the current Windows user,
    /// so connections.json is useless if copied to another account or machine.
    /// </summary>
    public static class Secrets
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RemoteManager.v1.credential");

        public static string? Protect(string? plain)
        {
            if (string.IsNullOrEmpty(plain)) return null;
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(bytes);
        }

        public static string? Unprotect(string? cipher)
        {
            if (string.IsNullOrEmpty(cipher)) return null;
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(cipher), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch (CryptographicException)
            {
                return null; // encrypted by another user/machine
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}
