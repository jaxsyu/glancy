using System.Net;
using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public class ImageOriginPolicyTests
{
    [Theory]
    [InlineData("127.1")]
    [InlineData("0x08080808")]
    [InlineData("134744072")]
    [InlineData("010.010.010.010")]
    [InlineData("0.0.0.0")]
    [InlineData("10.1.2.3")]
    [InlineData("100.65.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("172.31.255.255")]
    [InlineData("192.0.0.1")]
    [InlineData("192.0.2.2")]
    [InlineData("192.168.0.1")]
    [InlineData("198.18.1.1")]
    [InlineData("198.19.255.255")]
    [InlineData("198.51.100.1")]
    [InlineData("203.0.113.1")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("[::1]")]
    [InlineData("[::ffff:8.8.8.8]")]
    [InlineData("[64:ff9b::808:808]")]
    [InlineData("[2001:db8::1]")]
    [InlineData("[2001:2::1]")]
    [InlineData("[2002::808:808]")]
    [InlineData("[3fff:fff::1]")]
    [InlineData("[fd00::1]")]
    [InlineData("[fe80::1%25lo]")]
    [InlineData("[2606:4700:4700::1111%25eth0]")]
    [InlineData("localhost")]
    [InlineData("printer")]
    [InlineData("a.local")]
    [InlineData("a.invalid")]
    [InlineData("foo.home.arpa")]
    [InlineData("server.localhost")]
    [InlineData("foo..com")]
    [InlineData("foo.com.")]
    [InlineData("folder_1.com")]
    [InlineData("name:pass@example.com")]
    [InlineData("@example.com")]
    [InlineData("example.com:0")]
    [InlineData("ex%61mple.com")]
    public void RejectsBeforeConsultingDnsOrProxy(string host) =>
        Assert.Null(ImageOriginPolicy.Parse("https://" + host + "/image.jpg"));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("[2606:4700:4700::1111]")]
    [InlineData("example.com:8443")]
    [InlineData("图像.example.com")]
    public void AcceptsOrdinaryHttpsAndPreservesSignedQuery(string host)
    {
        var uri = ImageOriginPolicy.Parse("https://" + host + "/a%20b?q=a%2fb#abc");
        Assert.NotNull(uri);
        Assert.Equal("/a%20b?q=a%2fb", uri.PathAndQuery);
        Assert.Empty(uri.Fragment);
    }

    [Theory]
    [InlineData("http://example.org/p")]
    [InlineData("javascript:alert(0)")]
    [InlineData("data:image/png,foo")]
    [InlineData("file:///C:/test")]
    [InlineData("//user@example.com/a")]
    [InlineData("https://[::1]/a")]
    [InlineData("///evil.com/a")]
    [InlineData("https:127.0.0.1")]
    [InlineData("//0x08080808")]
    [InlineData("#anchor")]
    [InlineData("a\r\nX: 1")]
    [InlineData(@"\evil")]
    public void RechecksEveryLocationAndRefusesDowngrade(string location) =>
        Assert.Null(ImageOriginPolicy.Redirect(new("https://example.com/p"), location));

    [Theory]
    [InlineData("![bad](http://127.0.0.1/m)\n\n![next](//img.example.com/b)", "https://img.example.com/b")]
    [InlineData("![abc](http://img.example.com/a)\n\n![b](//img.example.com/b)", "https://img.example.com/a")]
    [InlineData("![a](p.png)\n\n[![label](https://img.example.com/x)](a.md)", "https://img.example.com/x")]
    [InlineData("| image | alt |\n| --- | --- |\n|![a](//img.example.com/a)|b|\n\n![b](//img.example.com/b)", null)]
    [InlineData("~~~md\n![a](//img.example.com/a)\n~~~", null)]
    public void OnlyTheFirstEligibleReferenceCanRunAhead(string text, string? url)
    {
        var model = Glancy.Reading.MarkdownReader.Parse(text);
        Assert.Equal(url, Glancy.Reading.FirstPicture.Find(model)?.Address.Value);
    }

    [Fact]
    public void SyntheticMappingsRequireAKnownTlsOriginAndHomogeneousNonLocalAnswers()
    {
        var a = IPAddress.Parse("198.18.1.5");
        var b = IPAddress.Parse("198.19.10.3");
        var host = new Uri("https://raw.githubusercontent.com/a");
        Assert.True(ImageOriginPolicy.Allowed(host, [a, b], []));
        Assert.False(ImageOriginPolicy.Allowed(host, [a, b], [b.MapToIPv6()]));
        Assert.False(ImageOriginPolicy.Allowed(host, [a, IPAddress.Loopback], []));
        Assert.False(ImageOriginPolicy.Allowed(host, [a, IPAddress.Parse("8.8.8.8")], []));
        Assert.False(ImageOriginPolicy.Allowed(host, [], []));
        foreach (var url in new[] { "https://raw.githubusercontent.com:444/a", "https://198.18.1.5/",
            "https://raw.githubusercontent.com.example.net/", "http://raw.githubusercontent.com/a" })
            Assert.False(ImageOriginPolicy.Allowed(new Uri(url), [a], []));
    }

    [Fact]
    public void APrivateOrLocalAnswerRejectsTheEntireSet()
    {
        var a = IPAddress.Parse("8.8.8.8");
        var b = IPAddress.Parse("2606:4700:4700::1111");
        Assert.True(ImageOriginPolicy.Allowed([a, b], [IPAddress.Loopback]));
        Assert.False(ImageOriginPolicy.Allowed([], []));
        Assert.False(ImageOriginPolicy.Allowed([a, b], [b]));
        Assert.False(ImageOriginPolicy.Allowed([a, b], [a.MapToIPv6()]));
        Assert.False(ImageOriginPolicy.Allowed([a, IPAddress.Loopback], []));
        Assert.False(ImageOriginPolicy.Allowed([a, IPAddress.Parse("198.18.5.10")], []));
        Assert.False(ImageOriginPolicy.Allowed([IPAddress.Parse("198.18.5.10")], []));
    }
}
