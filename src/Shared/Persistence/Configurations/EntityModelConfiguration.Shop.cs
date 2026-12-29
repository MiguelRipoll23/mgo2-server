using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Persistence.Configurations;

/// <summary>Reward shop catalogue, purchase and skin mappings.</summary>
internal static partial class EntityModelConfiguration
{
    private static void ConfigureShop(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ShopItem>(entity =>
        {
            entity.HasIndex(item => new { item.GearSlot, item.Color }).IsUnique();
        });

        modelBuilder.Entity<ShopPurchase>(entity =>
        {
            // An account owns an item once, whatever two simultaneous requests do.
            entity.HasIndex(purchase => new { purchase.AccountIdentifier, purchase.ItemIdentifier }).IsUnique();
            entity.Property(purchase => purchase.PurchasedAt).HasDefaultValueSql("now()");
            entity.HasOne(purchase => purchase.Account)
                .WithMany()
                .HasForeignKey(purchase => purchase.AccountIdentifier)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(purchase => purchase.Item)
                .WithMany()
                .HasForeignKey(purchase => purchase.ItemIdentifier)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ShopServicePayment>(entity =>
        {
            entity.Property(payment => payment.PaidAt).HasDefaultValueSql("now()");
            entity.HasOne(payment => payment.Account)
                .WithMany()
                .HasForeignKey(payment => payment.AccountIdentifier)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(payment => payment.Character)
                .WithMany()
                .HasForeignKey(payment => payment.CharacterIdentifier)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(payment => payment.Item)
                .WithMany()
                .HasForeignKey(payment => payment.ItemIdentifier)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CharacterShopSkin>(entity =>
        {
            entity.HasKey(skin => new { skin.CharacterIdentifier, skin.SkinIndex });
            entity.HasOne(skin => skin.Character)
                .WithMany()
                .HasForeignKey(skin => skin.CharacterIdentifier)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(skin => skin.Item)
                .WithMany()
                .HasForeignKey(skin => skin.ItemIdentifier)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
