using System.Text;
using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public sealed class PropertyListTests
{
    [Theory]
    [InlineData("<plist><dict/></plist>", true)]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n<plist version=\"1.0\"><dict><key>语言</key><array><string>中&amp;英</string><true/><false/><data>YWJj\n</data><date>2026-12-30T00:00:00Z</date><real>1.2</real><integer>-4</integer></array></dict></plist>", true)]
    [InlineData("<plist><array><key>bad</key></array></plist>", false)]
    [InlineData("<plist><integer>not integer</integer></plist>", false)]
    [InlineData("<plist><string><array/></string></plist>", false)]
    [InlineData("<plist><data>!!!</data></plist>", false)]
    [InlineData("<plist><script/></plist>", false)]
    [InlineData("<plist><dict><key>x</key></dict></plist>", false)]
    [InlineData("<plist><array/><array/></plist>", false)]
    [InlineData("<plist><dict/></plist><html/>", false)]
    [InlineData("<?xml-stylesheet href='remote'?> <plist><dict/></plist>", false)]
    [InlineData("<!DOCTYPE plist [<!ENTITY test SYSTEM 'file:///x'>]><plist><string>&test;</string></plist>", false)]
    [InlineData("<plist><string xml:base='https://example.invalid'>x</string></plist>", false)]
    [InlineData("<plist><string>x<?handler run?>y</string></plist>", false)]
    [InlineData("not a property list", false)]
    public void OnlyPassiveXmlValues(string source, bool valid) =>
        Assert.Equal(valid, PropertyList.Valid(Encoding.UTF8.GetBytes(source)));

    // Generated from plain values using Python plistlib, including shared
    // strings, UTF-16, extended counts, dictionaries, dates and real values.
    [Theory]
    [InlineData("YnBsaXN0MDDRAQJReBABCAsNAAAAAAAAAQEAAAAAAAAAAwAAAAAAAAAAAAAAAAAAAA8=")]
    [InlineData("YnBsaXN0MDCoAQIDBAUGBwgICRABI0ACZmZmZmZmY3gUU9GQ6GLYPd4ARHRlc3QzQcf6SAAAAAAIERITFR4lKi8AAAAAAAABAQAAAAAAAAAJAAAAAAAAAAAAAAAAAAAAOA==")]
    [InlineData("YnBsaXN0MDDSAQIBA1ROYW1lVW90aGVy0QQFUXgQFwgNEhgbHQAAAAAAAAEBAAAAAAAAAAYAAAAAAAAAAAAAAAAAAAAf")]
    [InlineData("YnBsaXN0MDChAV8QJGxvbmdsb25nbG9uZ2xvbmdsb25nbG9uZ2xvbmdsb25nbG9uZwgKAAAAAAAAAQEAAAAAAAAAAgAAAAAAAAAAAAAAAAAAADE=")]
    public void BinaryGraphRequiresItsWholeTable(string base64)
    {
        var bytes = Convert.FromBase64String(base64);
        Assert.True(PropertyList.Valid(bytes));
        for (int n = 0; n < bytes.Length; ++n)
            Assert.False(PropertyList.Valid(bytes.AsSpan(0, n)));
        for (int i = 8; i < bytes.Length; ++i)
        {
            byte saved = bytes[i];
            bytes[i] = 255;
            _ = PropertyList.Valid(bytes);
            bytes[i] = saved;
        }
    }

    [Theory]
    [InlineData(0x23, 0x7FF8000000000000L)]
    [InlineData(0x33, 0x7FF0000000000000L)]
    [InlineData(0x33, 0x7FEFFFFFFFFFFFFFL)]
    public void BinaryRealAndDateHaveValidValues(int type, long bits)
    {
        var bytes = new byte[50];
        "bplist00"u8.CopyTo(bytes);
        bytes[8] = (byte)type;
        bytes[17] = 8;
        bytes[^26] = bytes[^25] = bytes[^17] = 1;
        bytes[^1] = 17;
        Assert.True(PropertyList.Valid(bytes));
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(9), bits);
        Assert.False(PropertyList.Valid(bytes));
    }

    [Fact]
    public void RejectsDeepAndCyclicContainers()
    {
        var data = Convert.FromBase64String("YnBsaXN0MDChAaECUXgICgwAAAAAAAABAQAAAAAAAAADAAAAAAAAAAAAAAAAAAAADg==");
        Assert.True(PropertyList.Valid(data));
        data[11] = 0;
        Assert.False(PropertyList.Valid(data));
        string deep = "<plist>" + string.Concat(Enumerable.Repeat("<array>", 65)) +
            string.Concat(Enumerable.Repeat("</array>", 65)) + "</plist>";
        Assert.False(PropertyList.Valid(Encoding.UTF8.GetBytes(deep)));
    }
}
