using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TradingAssistant.Infrastructure.MarketData;
using TradingAssistant.Infrastructure.News;

namespace TradingAssistant.Infrastructure.Identity;

public sealed class TradingAssistantDbContext(
    DbContextOptions<TradingAssistantDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<MarketDataProviderConfiguration> MarketDataProviders => Set<MarketDataProviderConfiguration>();
    public DbSet<MarketInstrumentConfiguration> MarketInstruments => Set<MarketInstrumentConfiguration>();
    public DbSet<MarketTickEntity> MarketTicks => Set<MarketTickEntity>();
    public DbSet<MarketCandleEntity> MarketCandles => Set<MarketCandleEntity>();
    public DbSet<MarketDataServiceLog> MarketDataServiceLogs => Set<MarketDataServiceLog>();
    public DbSet<NewsProviderConfiguration> NewsProviders => Set<NewsProviderConfiguration>();
    public DbSet<NewsArticleEntity> NewsArticles => Set<NewsArticleEntity>();
    public DbSet<NewsAnalysisEntity> NewsAnalyses => Set<NewsAnalysisEntity>();
    public DbSet<NewsServiceLog> NewsServiceLogs => Set<NewsServiceLog>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(user => user.DisplayName).HasMaxLength(100);
            entity.HasIndex(user => user.NormalizedEmail)
                .IsUnique()
                .HasDatabaseName("EmailIndex");
        });

        builder.Entity<RefreshToken>(entity =>
        {
            entity.ToTable("refresh_tokens");
            entity.HasKey(token => token.Id);
            entity.Property(token => token.TokenHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(token => token.TokenHash).IsUnique();
            entity.HasIndex(token => new { token.UserId, token.ExpiresAt });
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(token => token.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<MarketDataProviderConfiguration>(entity =>
        {
            entity.ToTable("market_data_providers");
            entity.HasKey(provider => provider.Id);
            entity.Property(provider => provider.Provider).HasMaxLength(40).IsRequired();
            entity.Property(provider => provider.Transport).HasMaxLength(24).IsRequired();
            entity.Property(provider => provider.EncryptedCredentials).IsRequired();
            entity.Property(provider => provider.LastError).HasMaxLength(500);
            entity.HasIndex(provider => provider.Provider).IsUnique();
        });

        builder.Entity<MarketInstrumentConfiguration>(entity =>
        {
            entity.ToTable("market_instruments");
            entity.HasKey(instrument => instrument.Id);
            entity.Property(instrument => instrument.Provider).HasMaxLength(40).IsRequired();
            entity.Property(instrument => instrument.CanonicalSymbol).HasMaxLength(40).IsRequired();
            entity.Property(instrument => instrument.ProviderSymbol).HasMaxLength(80).IsRequired();
            entity.Property(instrument => instrument.ProviderInstrumentId).HasMaxLength(80).IsRequired();
            entity.HasIndex(instrument => new { instrument.Provider, instrument.ProviderInstrumentId })
                .IsUnique();
            entity.HasIndex(instrument => instrument.CanonicalSymbol);
        });

        builder.Entity<MarketTickEntity>(entity =>
        {
            entity.ToTable("market_ticks");
            entity.HasKey(tick => tick.Id);
            entity.Property(tick => tick.Provider).HasMaxLength(40).IsRequired();
            entity.Property(tick => tick.CanonicalSymbol).HasMaxLength(40).IsRequired();
            entity.Property(tick => tick.ProviderInstrumentId).HasMaxLength(80).IsRequired();
            entity.Property(tick => tick.ExternalId).HasMaxLength(120);
            entity.Property(tick => tick.Price).HasPrecision(24, 10);
            entity.Property(tick => tick.Quantity).HasPrecision(24, 10);
            entity.Property(tick => tick.CumulativeVolume).HasPrecision(24, 10);
            entity.HasIndex(tick => new { tick.CanonicalSymbol, tick.ObservedAt });
            entity.HasIndex(tick => tick.ReceivedAt);
            entity.HasIndex(tick => new { tick.Provider, tick.ProviderInstrumentId, tick.ExternalId })
                .IsUnique()
                .HasFilter("\"ExternalId\" IS NOT NULL");
            entity.HasIndex(tick => new { tick.IsAggregated, tick.Id });
        });

        builder.Entity<MarketCandleEntity>(entity =>
        {
            entity.ToTable("market_candles");
            entity.HasKey(candle => candle.Id);
            entity.Property(candle => candle.CanonicalSymbol).HasMaxLength(40).IsRequired();
            entity.Property(candle => candle.Interval).HasMaxLength(8).IsRequired();
            entity.Property(candle => candle.FirstTickAt).IsRequired();
            entity.Property(candle => candle.LastTickAt).IsRequired();
            entity.Property(candle => candle.Open).HasPrecision(24, 10);
            entity.Property(candle => candle.High).HasPrecision(24, 10);
            entity.Property(candle => candle.Low).HasPrecision(24, 10);
            entity.Property(candle => candle.Close).HasPrecision(24, 10);
            entity.Property(candle => candle.Volume).HasPrecision(24, 10);
            entity.HasIndex(candle => new { candle.CanonicalSymbol, candle.Interval, candle.OpenTime })
                .IsUnique();
        });

        builder.Entity<MarketDataServiceLog>(entity =>
        {
            entity.ToTable("market_data_service_logs");
            entity.HasKey(log => log.Id);
            entity.Property(log => log.Provider).HasMaxLength(40);
            entity.Property(log => log.Level).HasMaxLength(12).IsRequired();
            entity.Property(log => log.Event).HasMaxLength(60).IsRequired();
            entity.Property(log => log.Message).HasMaxLength(2000).IsRequired();
            entity.HasIndex(log => log.OccurredAt);
        });

        builder.Entity<NewsProviderConfiguration>(entity =>
        {
            entity.ToTable("news_providers");
            entity.HasKey(provider => provider.Id);
            entity.Property(provider => provider.Provider).HasMaxLength(40).IsRequired();
            entity.Property(provider => provider.SourceUrl).HasMaxLength(2048).IsRequired();
            entity.Property(provider => provider.IntegrationType).HasMaxLength(16).IsRequired();
            entity.Property(provider => provider.LastError).HasMaxLength(500);
            entity.HasIndex(provider => provider.Provider).IsUnique();
            entity.HasIndex(provider => new { provider.IsEnabled, provider.NextRunAt });
        });

        builder.Entity<NewsArticleEntity>(entity =>
        {
            entity.ToTable("news_articles");
            entity.HasKey(article => article.Id);
            entity.Property(article => article.Provider).HasMaxLength(40).IsRequired();
            entity.Property(article => article.Fingerprint).HasMaxLength(64).IsRequired();
            entity.Property(article => article.ExternalId).HasMaxLength(200);
            entity.Property(article => article.Title).HasMaxLength(500).IsRequired();
            entity.Property(article => article.Summary).HasMaxLength(4000);
            entity.Property(article => article.Url).HasMaxLength(2048).IsRequired();
            entity.Property(article => article.RawData).IsRequired();
            entity.HasIndex(article => new { article.Provider, article.Fingerprint }).IsUnique();
            entity.HasIndex(article => article.PublishedAt);
            entity.HasIndex(article => article.FetchedAt);
        });

        builder.Entity<NewsAnalysisEntity>(entity =>
        {
            entity.ToTable("news_analysis");
            entity.HasKey(analysis => analysis.Id);
            entity.Property(analysis => analysis.Status).HasMaxLength(16).IsRequired();
            entity.Property(analysis => analysis.Sentiment).HasMaxLength(32);
            entity.Property(analysis => analysis.Impact).HasMaxLength(32);
            entity.Property(analysis => analysis.AnalysisJson).HasColumnType("jsonb");
            entity.Property(analysis => analysis.LastError).HasMaxLength(500);
            entity.HasIndex(analysis => analysis.NewsArticleId).IsUnique();
            entity.HasIndex(analysis => new { analysis.Status, analysis.NextAttemptAt });
            entity.HasOne<NewsArticleEntity>()
                .WithOne()
                .HasForeignKey<NewsAnalysisEntity>(analysis => analysis.NewsArticleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<NewsServiceLog>(entity =>
        {
            entity.ToTable("news_service_logs");
            entity.HasKey(log => log.Id);
            entity.Property(log => log.Provider).HasMaxLength(40);
            entity.Property(log => log.Level).HasMaxLength(12).IsRequired();
            entity.Property(log => log.Event).HasMaxLength(60).IsRequired();
            entity.Property(log => log.Message).HasMaxLength(2000).IsRequired();
            entity.HasIndex(log => log.OccurredAt);
        });
    }
}
