using System.Globalization;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TradingAssistant.Application.MarketData;

namespace TradingAssistant.Infrastructure.MarketData.Adapters;

public sealed class BinanceMarketDataAdapter(
    IHttpClientFactory httpClientFactory,
    ILogger<BinanceMarketDataAdapter> logger) : IMarketDataAdapter
{
    public string ProviderName => "Binance";

    public async IAsyncEnumerable<MarketDataTick> StreamAsync(
        MarketDataConnection connection,
        IReadOnlyList<MarketInstrument> instruments,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (connection.Transport.Equals("RestPolling", StringComparison.OrdinalIgnoreCase))
        {
            await foreach (var tick in PollTradesAsync(instruments, cancellationToken))
            {
                yield return tick;
            }

            yield break;
        }

        var streams = string.Join('/', instruments.Select(instrument =>
            $"{instrument.ProviderSymbol.ToLowerInvariant()}@trade"));
        if (string.IsNullOrWhiteSpace(streams))
        {
            yield break;
        }

        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(
            new Uri($"wss://stream.binance.com:9443/stream?streams={Uri.EscapeDataString(streams)}"),
            cancellationToken);
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            message.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    yield break;
                }

                message.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            using var document = JsonDocument.Parse(message.ToArray());
            var data = document.RootElement.TryGetProperty("data", out var wrapped)
                ? wrapped
                : document.RootElement;
            if (TryParseTrade(data, instruments, out var tick))
            {
                yield return tick!;
            }
            else
            {
                logger.LogWarning("Dropped a Binance trade message that could not be mapped to a configured instrument.");
            }
        }
    }

    public bool TryParseWebhook(
        JsonElement payload,
        IReadOnlyList<MarketInstrument> instruments,
        out MarketDataTick? tick)
    {
        tick = null;
        return false;
    }

    private async IAsyncEnumerable<MarketDataTick> PollTradesAsync(
        IReadOnlyList<MarketInstrument> instruments,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient("Binance");
        while (!cancellationToken.IsCancellationRequested)
        {
            foreach (var instrument in instruments)
            {
                var response = await client.GetAsync(
                    $"api/v3/trades?symbol={Uri.EscapeDataString(instrument.ProviderSymbol)}&limit=100",
                    cancellationToken);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                foreach (var item in document.RootElement.EnumerateArray())
                {
                    if (TryParseTrade(item, [instrument], out var tick))
                    {
                        yield return tick!;
                    }
                    else
                    {
                        logger.LogWarning(
                            "Dropped a Binance REST trade that could not be mapped for {ProviderSymbol}.",
                            instrument.ProviderSymbol);
                    }
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
    }

    private static bool TryParseTrade(
        JsonElement payload,
        IReadOnlyList<MarketInstrument> instruments,
        out MarketDataTick? tick)
    {
        tick = null;
        if (!TryString(payload, "s", out var symbol)
            || !TryString(payload, "p", out var priceText)
            || !decimal.TryParse(priceText, CultureInfo.InvariantCulture, out var price)
            || !TryInt64(payload, "T", out var timestamp)
            || !TryString(payload, "t", out var tradeId))
        {
            return false;
        }

        var instrument = instruments.FirstOrDefault(item =>
            item.ProviderSymbol.Equals(symbol, StringComparison.OrdinalIgnoreCase));
        if (instrument is null)
        {
            return false;
        }

        decimal? quantity = TryString(payload, "q", out var quantityText)
            && decimal.TryParse(quantityText, CultureInfo.InvariantCulture, out var parsedQuantity)
                ? parsedQuantity
                : null;
        tick = new MarketDataTick(
            "Binance",
            instrument.CanonicalSymbol,
            instrument.ProviderInstrumentId,
            DateTimeOffset.FromUnixTimeMilliseconds(timestamp),
            price,
            quantity,
            null,
            tradeId);
        return true;
    }

    private static bool TryString(JsonElement payload, string propertyName, out string value)
    {
        value = string.Empty;
        if (!payload.TryGetProperty(propertyName, out var property))
        {
            return false;
        }

        value = property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? string.Empty
            : property.ToString();
        return value.Length > 0;
    }

    private static bool TryInt64(JsonElement payload, string propertyName, out long value)
    {
        value = 0;
        return payload.TryGetProperty(propertyName, out var property) && property.TryGetInt64(out value);
    }
}
