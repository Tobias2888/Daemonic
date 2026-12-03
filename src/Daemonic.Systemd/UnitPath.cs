using System.Text;

namespace Daemonic.Systemd;

/// <summary>
/// Converts between unit names and systemd D-Bus object paths
/// (same encoding as <c>sd_bus_path_encode</c>: every byte that is not
/// [A-Za-z0-9], and a leading digit, becomes <c>_xx</c>).
/// </summary>
public static class UnitPath
{
    public const string Prefix = "/org/freedesktop/systemd1/unit";

    public static string Encode(string unitName)
    {
        if (unitName.Length == 0)
        {
            return Prefix + "/_";
        }

        byte[] bytes = Encoding.UTF8.GetBytes(unitName);
        StringBuilder sb = new StringBuilder(Prefix.Length + 1 + bytes.Length * 3);
        sb.Append(Prefix).Append('/');
        for (int i = 0; i < bytes.Length; i++)
        {
            byte b = bytes[i];
            bool letter = b is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z';
            bool digit = b is >= (byte)'0' and <= (byte)'9';
            if (letter || (digit && i > 0))
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('_').Append(b.ToString("x2"));
            }
        }
        return sb.ToString();
    }

    public static string? Decode(string objectPath)
    {
        if (!objectPath.StartsWith(Prefix + "/", StringComparison.Ordinal))
        {
            return null;
        }

        string encoded = objectPath[(Prefix.Length + 1)..];
        if (encoded == "_")
        {
            return string.Empty;
        }

        List<byte> bytes = new List<byte>(encoded.Length);
        for (int i = 0; i < encoded.Length; i++)
        {
            char c = encoded[i];
            if (c == '_' && i + 2 < encoded.Length)
            {
                bytes.Add(Convert.ToByte(encoded.Substring(i + 1, 2), 16));
                i += 2;
            }
            else
            {
                bytes.Add((byte)c);
            }
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }
}
