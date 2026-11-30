using System.Security.Cryptography;
using System.Text;

namespace Kapwa.Core;

internal static class Sha256Hex
{
    public static string Of(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}