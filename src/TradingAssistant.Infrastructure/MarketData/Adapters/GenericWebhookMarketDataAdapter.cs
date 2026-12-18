using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using TradingAssistant.Application.MarketData;

namespace TradingAssistant.Infrastructure.MarketData.Adapters;

public sealed class GenericWebhookMarketDataAdapter : IMarketDataAdapter
{
    public string ProviderName => "GenericWebhook";

    public async IAsyncEnumerable<MarketDataTick> StreamAsync(
        MarketDataConnection connection,
        IReadOnlyList<MarketInstrument> instruments,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        cancellationToken.ThrowIfCancellationRequested();
        yield break;
    }

    public bool TryParseWebhook(
        JsonElement payload,
        IReadOnlyList<MarketInstrument> instruments,
        out MarketDataTick? tick)
    {
        tick = null;
        if (payload.ValueKind != JsonValueKind.Object
            || !TryProperty(payload, "symbol", out var symbol)
            || !TryProperty(payload, "price", out var priceText)
            || !decimal.TryParse(priceText, CultureInfo.InvariantCulture, out var price)
            || price <= 0)
        {
            return false;
        }

        var instrument = instruments.FirstOrDefault(item =>
            item.ProviderSymbol.Equals(symbol, StringComparison.OrdinalIgnoreCase)
            || item.CanonicalSymbol.Equals(symbol, StringComparison.OrdinalIgnoreCase)
            || item.ProviderInstrumentId.Equals(symbol, StringComparison.OrdinalIgnoreCase));
        if (instrument is null)
        {
            return false;
        }

        var observedAt = DateTimeOffset.UtcNow;
        if (TryProperty(payload, "timestamp", out var timestampText))
        {
            if (long.TryParse(timestampText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch))
            {
                try
                {
                    observedAt = epoch > 10_000_000_000
                        ? DateTimeOffset.FromUnixTimeMilliseconds(epoch)
                        : DateTimeOffset.FromUnixTimeSeconds(epoch);
                }
                catch (ArgumentOutOfRangeException)
                {
                    return false;
                }
            }
            else if (DateTimeOffset.TryParse(
                timestampText,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var parsed))
            {
                observedAt = parsed.ToUniversalTime();
            }
            else
            {
                return false;
            }
        }

        decimal? quantity = TryProperty(payload, "quantity", out var quantityText)
            && decimal.TryParse(quantityText, CultureInfo.InvariantCulture, out var parsedQuantity)
                ? parsedQuantity
                : null;
        decimal? volume = TryProperty(payload, "volume", out var volumeText)
            && decimal.TryParse(volumeText, CultureInfo.InvariantCulture, out var parsedVolume)
                ? parsedVolume
                : null;
        if (quantity < 0 || volume < 0)
        {
            return false;
        }
        var externalId = TryProperty(payload, "id", out var id) ? id : null;
        if (externalId?.Length > 120)
        {
            return false;
        }
        tick = new MarketDataTick(
            ProviderName,
            instrument.CanonicalSymbol,
            instrument.ProviderInstrumentId,
            observedAt,
            price,
            quantity,
            volume,
            externalId);
        return true;
    }

    private static bool TryProperty(JsonElement payload, string name, out string value)
    {
        value = string.Empty;
        if (!payload.TryGetProperty(name, out var property))
        {
            return false;
        }

        value = property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? string.Empty
            : property.ToString();
        return value.Length > 0;
    }
}
