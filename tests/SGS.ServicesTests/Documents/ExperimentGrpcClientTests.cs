using SGS.Experiments.Execution;

namespace SGS.ServicesTests.Documents;

public sealed class ExperimentGrpcClientTests
{
    [Theory]
    [InlineData("https://semantic.example.com")]
    [InlineData("https://semantic.example.com/service")]
    [InlineData("http://localhost:5001")]
    [InlineData("http://127.0.0.1:5001")]
    [InlineData("http://[::1]:5001")]
    public void Valid_endpoint_is_preserved(string endpoint)
    {
        Assert.True(ExperimentGrpcClient.TryValidateEndpoint(endpoint, out var uri));
        Assert.Equal(new Uri(endpoint), uri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/relative")]
    [InlineData("http://semantic.example.com")]
    [InlineData("ftp://localhost")]
    [InlineData("https://user:password@semantic.example.com")]
    [InlineData("https://semantic.example.com?key=value")]
    [InlineData("https://semantic.example.com#fragment")]
    [InlineData("http://localhost?key=value")]
    public void Invalid_endpoint_is_rejected(string endpoint)
    {
        Assert.False(ExperimentGrpcClient.TryValidateEndpoint(endpoint, out var uri));
        Assert.Null(uri);
    }

    [Fact]
    public void Client_rejects_unsafe_endpoint_before_channel_creation()
    {
        Assert.Throws<ArgumentException>(() => new ExperimentGrpcClient(
            new Uri("http://semantic.example.com"), "test-key", 60));
    }
}
