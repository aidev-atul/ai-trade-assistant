using System.Buffers.Binary;
using System.Globalization;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TradingAssistant.Application.MarketData;

namespace TradingAssistant.Infrastructure.MarketData.Adapters;

public sealed class ZerodhaMarketDataAdapter(ILogger<ZerodhaMarketDataAdapter> logger) : IMarketDataAdapter
{
    public string ProviderName => "Zerodha";

    public async IAsyncEnumerable<MarketDataTick> StreamAsync(
        MarketDataConnection connection,
        IReadOnlyList<MarketInstrument> instruments,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!connection.Credentials.TryGetValue("ApiKey", out var apiKey)
            || !connection.Credentials.TryGetValue("AccessToken", out var accessToken)
            || string.IsNullOrWhiteSpace(apiKey)
            || string.IsNullOrWhiteSpace(accessToken))
        {
            throw new InvalidOperationException("Zerodha requires an API key and a current access token.");
        }

        var tokens = instruments
            .Select(instrument => int.TryParse(instrument.ProviderInstrumentId, out var token) ? token : (int?)null)
            .ToArray();
        if (tokens.Any(token => token is null))
        {
            throw new InvalidOperationException("Zerodha instrument identifiers must be numeric instrument tokens.");
        }

        using var socket = new ClientWebSocket();
        var uri = new Uri(
            $"wss://ws.kite.trade?api_key={Uri.EscapeDataString(apiKey)}&access_token={Uri.EscapeDataString(accessToken)}");
        await socket.ConnectAsync(uri, cancellationToken);
        await SendJsonAsync(socket, new { a = "subscribe", v = tokens }, cancellationToken);
        await SendJsonAsync(socket, new { a = "mode", v = new object[] { "full", tokens } }, cancellationToken);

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

            if (result.MessageType != WebSocketMessageType.Binary)
            {
                continue;
            }

            foreach (var tick in ParsePackets(message.ToArray(), instruments))
            {
                yield return tick;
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

    private static async Task SendJsonAsync(
        ClientWebSocket socket,
        object message,
        CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
    }

    private IReadOnlyList<MarketDataTick> ParsePackets(
        ReadOnlySpan<byte> payload,
        IReadOnlyList<MarketInstrument> instruments)
    {
        var ticks = new List<MarketDataTick>();
        if (payload.Length < 2)
        {
            return ticks;
        }

        var packetCount = BinaryPrimitives.ReadUInt16BigEndian(payload);
        var offset = 2;
        for (var index = 0; index < packetCount && offset + 2 <= payload.Length; index++)
        {
            var packetLength = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(offset, 2));
            offset += 2;
            if (packetLength < 8 || offset + packetLength > payload.Length)
            {
                logger.LogWarning("Dropped a malformed Zerodha market-data packet.");
                break;
            }

            var packet = payload.Slice(offset, packetLength);
            offset += packetLength;
            var instrumentToken = BinaryPrimitives.ReadInt32BigEndian(packet);
            var instrument = instruments.FirstOrDefault(item =>
                int.TryParse(item.ProviderInstrumentId, NumberStyles.None, CultureInfo.InvariantCulture, out var token)
                    && token == instrumentToken);
            if (instrument is null)
            {
                continue;
            }

            var price = BinaryPrimitives.ReadInt32BigEndian(packet.Slice(4, 4)) / 100m;
            if (price <= 0)
            {
                continue;
            }

            decimal? quantity = packetLength >= 44
                ? BinaryPrimitives.ReadInt32BigEndian(packet.Slice(8, 4))
                : null;
            decimal? cumulativeVolume = packetLength >= 44
                ? BinaryPrimitives.ReadInt32BigEndian(packet.Slice(16, 4))
                : null;
            ticks.Add(new MarketDataTick(
                "Zerodha",
                instrument.CanonicalSymbol,
                instrument.ProviderInstrumentId,
                DateTimeOffset.UtcNow,
                price,
                quantity,
                cumulativeVolume,
                null));
        }

        return ticks;
    }
}
