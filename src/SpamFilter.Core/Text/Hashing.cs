using System.Security.Cryptography;
using System.Text;

namespace SpamFilter.Core.Text
{
    internal static class Hashing
    {
        private static readonly char[] Hex = "0123456789abcdef".ToCharArray();

        public static string Sha256Hex(string value, int hexChars)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? string.Empty));
                var chars = new char[hexChars];
                for (var i = 0; i < hexChars; i++)
                {
                    var b = bytes[i / 2];
                    chars[i] = Hex[(i % 2 == 0) ? b >> 4 : b & 0xF];
                }
                return new string(chars);
            }
        }
    }
}
