using System.Text;
using ProductImporter.Core.Text;

namespace ProductImporter.Tests.Unit;

public class ValueParserTests
{
    [Theory]
    [InlineData("12,5", 12.5)]
    [InlineData("12.5", 12.5)]
    [InlineData(" 1 234,50 ", 1234.5)]
    [InlineData("-3", -3)]
    [InlineData("0", 0)]
    public void TryParseDecimal_accepts_comma_and_dot(string text, double expected)
    {
        Assert.True(ValueParser.TryParseDecimal(text, out decimal value));
        Assert.Equal((decimal)expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.2.3")]
    [InlineData("1,2.3")]
    public void TryParseDecimal_rejects_invalid(string text) => Assert.False(ValueParser.TryParseDecimal(text, out _));

    [Theory]
    [InlineData("7", true, 7)]
    [InlineData("7,0", true, 7)]
    [InlineData("7,5", false, 0)]
    public void TryParseInt(string text, bool ok, int expected)
    {
        Assert.Equal(ok, ValueParser.TryParseInt(text, out int value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("TAK", true)]
    [InlineData("tak", true)]
    [InlineData("1", true)]
    [InlineData("x", true)]
    [InlineData("NIE", false)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    public void TryParseBool(string text, bool expected)
    {
        Assert.True(ValueParser.TryParseBool(text, out bool value));
        Assert.Equal(expected, value);
    }

    [Fact]
    public void TryParseBool_rejects_unknown() => Assert.False(ValueParser.TryParseBool("może", out _));

    [Fact]
    public void ToInvariant_uses_dot_and_trims_zeros() => Assert.Equal("32.1", ValueParser.ToInvariant(32.100m));
}

public class TextCleanerTests
{
    [Fact]
    public void CleanCode_removes_control_characters() => Assert.Equal("ABC-12", TextCleaner.CleanCode(" AB\tC-1\n2 "));

    [Theory]
    [InlineData("Nazwa Angielski", "nazwaangielski")]
    [InlineData("zdjęcie_1", "zdjecie1")]
    [InlineData("Ilość Zam Wiel", "ilosczamwiel")]
    [InlineData("Objętość jednostka", "objetoscjednostka")]
    public void NormalizeKey_removes_diacritics_and_separators(string input, string expected) =>
        Assert.Equal(expected, TextCleaner.NormalizeKey(input));
}

public class XlTextEncodingTests
{
    [Fact]
    public void Cyrillic_is_stored_as_cp1251_bytes_like_XL()
    {
        // data from the test database: "зубчате колесо" stored as cp1251 bytes (E7 F3 E1 F7 E0 F2 E5 ...)
        string encoded = XlTextEncoding.EncodeForDatabase("зубчате", 1251);
        byte[] bytesInDatabase = Encoding.GetEncoding(1250).GetBytes(encoded);
        Assert.Equal(new byte[] { 0xE7, 0xF3, 0xE1, 0xF7, 0xE0, 0xF2, 0xE5 }, bytesInDatabase);
        Assert.Equal("çóá÷ŕňĺ", encoded); // how it looks in SSMS
        Assert.Equal("зубчате", XlTextEncoding.DecodeFromDatabase(encoded, 1251));
    }

    [Fact]
    public void German_text_is_unchanged() => Assert.Equal("Öldichtung Kreiselmäher", XlTextEncoding.EncodeForDatabase("Öldichtung Kreiselmäher", 1252));

    [Theory]
    [InlineData("uk-UA", 1251)]
    [InlineData("ru-RU", 1251)]
    [InlineData("bg-BG", 1251)]
    [InlineData("en-GB", 1252)]
    [InlineData("da-DK", 1252)]
    [InlineData("ro-RO", 1250)]
    [InlineData("zh-CN", 1250)]
    [InlineData("", 1250)]
    public void CodePageForCulture(string culture, int expected) => Assert.Equal(expected, XlTextEncoding.CodePageForCulture(culture));

    [Fact]
    public void CanEncode_detects_unsupported_characters()
    {
        Assert.True(XlTextEncoding.CanEncode("Kæde og hjul", 1252));
        Assert.False(XlTextEncoding.CanEncode("зубчате", 1252));
    }
}
