using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Kadraj.Server;
using Xunit;

namespace Kadraj.Tests;

public class ServerTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.254")]
    [InlineData("192.168.1.20")]
    [InlineData("169.254.10.10")]
    [InlineData("::1")]
    [InlineData("::ffff:192.168.1.20")] // how Kestrel reports IPv4 clients on a dual-stack socket
    [InlineData("fe80::1")]
    [InlineData("fd12:3456::1")]
    public void Phones_on_the_local_network_are_let_in(string address) =>
        Assert.True(PhoneServer.IsLocalNetwork(IPAddress.Parse(address)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("172.15.0.1")]
    [InlineData("172.32.0.1")]
    [InlineData("192.169.0.1")]
    [InlineData("11.0.0.1")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("2001:4860:4860::8888")]
    public void Internet_addresses_are_refused(string address) =>
        Assert.False(PhoneServer.IsLocalNetwork(IPAddress.Parse(address)));

    [Fact]
    public void A_missing_address_is_refused() => Assert.False(PhoneServer.IsLocalNetwork(null));

    [Fact]
    public void The_content_policy_pins_the_phone_pages_own_script_and_style()
    {
        var page = PhoneServer.LoadPhonePage();
        var policy = PhoneServer.BuildContentPolicy(page);

        foreach (var tag in new[] { "script", "style" })
        {
            var start = page.IndexOf($"<{tag}>") + tag.Length + 2;
            var body = page[start..page.IndexOf($"</{tag}>", start)];
            Assert.Contains($"{tag}-src 'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(body)))}'", policy);
            // A second block would be blocked by the policy, so the page must keep to one of each.
            Assert.Equal(1, page.Split($"<{tag}").Length - 1);
        }
        Assert.StartsWith("default-src 'none'", policy);
        Assert.DoesNotContain("unsafe", policy);
    }

    [Fact]
    public void A_certificate_is_reused_only_for_the_addresses_it_covers()
    {
        IPAddress[] home = [IPAddress.Parse("192.168.1.20"), IPAddress.Loopback];
        using var cert = X509CertificateLoader.LoadPkcs12(Credentials.CreateCertificatePfx(home), null);

        Assert.True(cert.HasPrivateKey);
        Assert.True(Credentials.IsUsable(cert, home));
        Assert.False(Credentials.IsUsable(cert, [.. home, IPAddress.Parse("10.0.0.5")]));
        Assert.True(cert.NotAfter - cert.NotBefore < TimeSpan.FromDays(825)); // iOS limit
    }
}
