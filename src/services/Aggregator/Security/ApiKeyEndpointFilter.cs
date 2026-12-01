using System.Security.Cryptography;
using System.Text;

namespace Aggregator.Security
{
    // Exige o cabeçalho X-Api-Key quando Auth:ApiKey está configurada; sem chave, a API fica aberta (uso local).
    public class ApiKeyEndpointFilter : IEndpointFilter
    {
        public const string HeaderName = "X-Api-Key";

        private readonly byte[]? _expected;

        public ApiKeyEndpointFilter(IConfiguration configuration)
        {
            var key = configuration["Auth:ApiKey"];
            _expected = string.IsNullOrEmpty(key) ? null : Encoding.UTF8.GetBytes(key);
        }

        public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            if (_expected is null)
                return next(context);

            var provided = context.HttpContext.Request.Headers[HeaderName].ToString();
            var providedBytes = Encoding.UTF8.GetBytes(provided);

            if (providedBytes.Length == _expected.Length && CryptographicOperations.FixedTimeEquals(providedBytes, _expected))
                return next(context);

            return ValueTask.FromResult<object?>(
                Results.Json(new { message = "API key ausente ou inválida." }, statusCode: StatusCodes.Status401Unauthorized));
        }
    }
}
