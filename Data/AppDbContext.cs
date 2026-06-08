using Microsoft.EntityFrameworkCore;
using CoderBunny_API1.Models;

namespace CoderBunny_API1.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options)
            : base(options)
        {
        }

        // ===================== DBSets =====================
        public DbSet<Game> Game { get; set; }
        public DbSet<Player> Player { get; set; }
        public DbSet<GamePlayers> GamePlayers { get; set; }
        public DbSet<GameTurn> GameTurn { get; set; }
        public DbSet<GameMove> GameMove { get; set; }
        public DbSet<PlayerCard> PlayerCard { get; set; }
        public DbSet<PlayerCardUsage> PlayerCardUsage { get; set; }
        public DbSet<Result> Result { get; set; }
        public DbSet<CardMaster> CardMaster { get; set; }
        public DbSet<BoardConfig> BoardConfig { get; set; }
        public DbSet<PlayerFunctionCards> PlayerFunctionCards { get; set; }

        // ===================== Model Configuration =====================
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // ===================== PRIMARY KEYS (MANDATORY) =====================

            modelBuilder.Entity<CardMaster>()
                .HasKey(x => x.CardId);

            modelBuilder.Entity<Game>()
                .HasKey(x => x.GameId);

            modelBuilder.Entity<Player>()
                .HasKey(x => x.PlayerId);

            modelBuilder.Entity<PlayerCard>()
                .HasKey(x => x.PlayerCardId);

            modelBuilder.Entity<PlayerCardUsage>()
                .HasKey(x => x.UsageId);

            modelBuilder.Entity<GamePlayers>()
                .HasKey(x => x.GamePlayerId);

            modelBuilder.Entity<GameTurn>()
                .HasKey(x => x.GameTurnId);

            modelBuilder.Entity<GameMove>()
                .HasKey(x => x.MoveId);

            modelBuilder.Entity<Result>()
                .HasKey(x => x.ResultId);

            modelBuilder.Entity<BoardConfig>()
                .HasKey(x => x.Id);

            modelBuilder.Entity<PlayerFunctionCards>()
                .HasKey(x => x.Id);
        }
    }
}