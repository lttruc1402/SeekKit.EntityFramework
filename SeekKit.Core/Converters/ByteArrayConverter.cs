namespace SeekKit.Core.Converters;

/// <summary>Binary sort keys, such as a SQL Server <c>rowversion</c>.</summary>
internal sealed class ByteArrayConverter : TypeConverter<byte[]>
{
    // Keeps an empty array distinguishable from "no value", which is an empty string.
    private const string Prefix = "b:";

    public override string? ToString(byte[] value) => Prefix + Convert.ToBase64String(value);

    public override byte[] FromString(string? value)
    {
        if (value is null || !value.StartsWith(Prefix, StringComparison.Ordinal))
            throw new FormatException("Not a binary value.");

        return Convert.FromBase64String(value.Substring(Prefix.Length));
    }
}
