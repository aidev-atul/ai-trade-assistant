using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TradingAssistant.Infrastructure.Identity;

namespace TradingAssistant.Api.Controllers;

[ApiController]
[Route("api/market-data")]
[Authorize]
public sealed class MarketDataReadController(TradingAssistantDbContext dbContext) : ControllerBase
{
    [HttpGet("candles")]
    public async Task<ActionResult<IReadOnlyList<MarketCandleResponse>>> GetCandles(
        [FromQuery] string symbol,
        [FromQuery] string interval = "1m",
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] int limit = 500,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(symbol)
            || symbol.Length > 40
            || !interval.Equals("1m", StringComparison.OrdinalIgnoreCase)
            || limit is < 1 or > 5000
            || from is not null && to is not null && from > to)
        {
            return BadRequest(new { message = "Use a canonical symbol, interval 1m, valid time range, and limit from 1 to 5000." });
        }

        var query = dbContext.MarketCandles.AsNoTracking()
            .Where(candle => candle.CanonicalSymbol == symbol.Trim().ToUpperInvariant()
                && candle.Interval == interval.ToLowerInvariant());
        var sqliteStore = dbContext.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite";
        if (from is not null && !sqliteStore)
        {
            query = query.Where(candle => candle.OpenTime >= from);
        }
        if (to is not null && !sqliteStore)
        {
            query = query.Where(candle => candle.OpenTime <= to);
        }

        var candleEntities = sqliteStore
            ? await query.ToListAsync(cancellationToken)
            : await query.OrderByDescending(candle => candle.OpenTime)
                .Take(limit)
                .ToListAsync(cancellationToken);
        var candles = candleEntities
            .Where(candle => (!sqliteStore || from is null || candle.OpenTime >= from)
                && (!sqliteStore || to is null || candle.OpenTime <= to))
            .OrderByDescending(candle => candle.OpenTime)
            .Take(limit)
            .OrderBy(candle => candle.OpenTime)
            .Select(candle => new MarketCandleResponse(
                candle.CanonicalSymbol,
                candle.Interval,
                candle.OpenTime,
                candle.CloseTime,
                candle.Open,
                candle.High,
                candle.Low,
                candle.Close,
                candle.Volume,
                candle.TickCount))
            .ToList();
        return Ok(candles);
    }

    [HttpGet("ticks")]
    public async Task<ActionResult<IReadOnlyList<MarketTickResponse>>> GetTicks(
        [FromQuery] string symbol,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] int limit = 500,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(symbol)
            || symbol.Length > 40
            || limit is < 1 or > 5000
            || from is not null && to is not null && from > to)
        {
            return BadRequest(new { message = "Use a canonical symbol, valid time range, and limit from 1 to 5000." });
        }

        var query = dbContext.MarketTicks.AsNoTracking()
            .Where(tick => tick.CanonicalSymbol == symbol.Trim().ToUpperInvariant());
        var sqliteStore = dbContext.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite";
        if (from is not null && !sqliteStore)
        {
            query = query.Where(tick => tick.ObservedAt >= from);
        }
        if (to is not null && !sqliteStore)
        {
            query = query.Where(tick => tick.ObservedAt <= to);
        }

        var tickEntities = sqliteStore
            ? await query.ToListAsync(cancellationToken)
            : await query.OrderByDescending(tick => tick.ObservedAt)
                .Take(limit)
                .ToListAsync(cancellationToken);
        var ticks = tickEntities
            .Where(tick => (!sqliteStore || from is null || tick.ObservedAt >= from)
                && (!sqliteStore || to is null || tick.ObservedAt <= to))
            .OrderByDescending(tick => tick.ObservedAt)
            .Take(limit)
            .Select(tick => new MarketTickResponse(
                tick.Provider,
                tick.CanonicalSymbol,
                tick.ProviderInstrumentId,
                tick.ObservedAt,
                tick.Price,
                tick.Quantity,
                tick.CumulativeVolume))
            .ToList();
        return Ok(ticks);
    }
}

public sealed record MarketCandleResponse(
    string Symbol,
    string Interval,
    DateTimeOffset OpenTime,
    DateTimeOffset CloseTime,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    decimal Volume,
    long TickCount);

public sealed record MarketTickResponse(
    string Provider,
    string Symbol,
    string ProviderInstrumentId,
    DateTimeOffset ObservedAt,
    decimal Price,
    decimal? Quantity,
    decimal? CumulativeVolume);
