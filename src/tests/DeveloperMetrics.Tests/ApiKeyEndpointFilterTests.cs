using Aggregator.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace DeveloperMetrics.Tests
{
    public class ApiKeyEndpointFilterTests
    {
        private static ApiKeyEndpointFilter Filter(string? key) => new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Auth:ApiKey"] = key })
            .Build());

        private static async Task<(bool Called, object? Result)> Invoke(ApiKeyEndpointFilter filter, string? header)
        {
            var http = new DefaultHttpContext();
            if (header != null)
                http.Request.Headers[ApiKeyEndpointFilter.HeaderName] = header;

            var called = false;
            var result = await filter.InvokeAsync(
                new DefaultEndpointFilterInvocationContext(http),
                _ => { called = true; return ValueTask.FromResult<object?>("ok"); });
            return (called, result);
        }

        [Fact]
        public async Task Should_Allow_Everything_When_No_Key_Is_Configured()
        {
            var (called, _) = await Invoke(Filter(null), null);

            Assert.True(called);
        }

        [Fact]
        public async Task Should_Allow_Request_With_Correct_Key()
        {
            var (called, result) = await Invoke(Filter("secret"), "secret");

            Assert.True(called);
            Assert.Equal("ok", result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("wrong")]
        [InlineData("secret-and-more")]
        public async Task Should_Reject_Missing_Or_Wrong_Key_With_401(string? header)
        {
            var (called, result) = await Invoke(Filter("secret"), header);

            Assert.False(called);
            var json = Assert.IsAssignableFrom<IStatusCodeHttpResult>(result);
            Assert.Equal(401, json.StatusCode);
        }
    }
}
