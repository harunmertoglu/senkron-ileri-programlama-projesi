using Senkron.Agent.Services;

namespace Senkron.Agent.Tests;

public sealed class ServerAddressNormalizationTests
{
    [Theory]
    [InlineData("192.168.1.30", "https://192.168.1.30:5443")]
    [InlineData("192.168.1.30:6000", "https://192.168.1.30:6000")]
    [InlineData("https://192.168.1.30:5443/", "https://192.168.1.30:5443")]
    [InlineData(" https://10.0.0.5:5443 ", "https://10.0.0.5:5443")]
    public void AcceptsBareIpOrFullAddress(string input, string expected)
    {
        Assert.Equal(expected, ServerAddressChanger.Normalize(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://192.168.1.30:5443")]
    [InlineData("https://192.168.1.30:5443/hubs/senkron")]
    [InlineData("not an address")]
    public void RejectsAnythingThatIsNotAnHttpsServerRoot(string input)
    {
        Assert.Null(ServerAddressChanger.Normalize(input));
    }
}
