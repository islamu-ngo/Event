using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Options;

namespace Explore.API.Serialization;

/// <summary>
/// Narrows MVC content negotiation to the media types the API really serves, so runtime negotiation and the
/// published OpenAPI documents describe the same wire.
/// </summary>
/// <remarks>
/// The framework defaults register the legacy <c>text/json</c> alias on the System.Text.Json formatters and a
/// string formatter that the API explorer advertises as <c>text/plain</c> for every response type, although it
/// can only ever write <see cref="string"/> values. Both inflate every generated client with media types no
/// endpoint deliberately offers.
/// </remarks>
internal sealed class ApiMediaTypeFormatterSetup : IConfigureOptions<MvcOptions>
{
    internal const string LegacyJsonMediaType = "text/json";

    /// <inheritdoc />
    public void Configure(MvcOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        foreach (SystemTextJsonOutputFormatter formatter in options.OutputFormatters.OfType<SystemTextJsonOutputFormatter>())
            formatter.SupportedMediaTypes.Remove(LegacyJsonMediaType);
        foreach (SystemTextJsonInputFormatter formatter in options.InputFormatters.OfType<SystemTextJsonInputFormatter>())
            formatter.SupportedMediaTypes.Remove(LegacyJsonMediaType);

        for (int index = 0; index < options.OutputFormatters.Count; index++)
        {
            if (options.OutputFormatters[index].GetType() == typeof(StringOutputFormatter))
                options.OutputFormatters[index] = new PlainTextStringOutputFormatter();
        }
    }

    /// <summary>Writes and advertises <c>text/plain</c> only for actions whose result type is <see cref="string"/>.</summary>
    private sealed class PlainTextStringOutputFormatter : StringOutputFormatter
    {
        /// <inheritdoc />
        protected override bool CanWriteType(Type? type) => type == typeof(string);
    }
}
