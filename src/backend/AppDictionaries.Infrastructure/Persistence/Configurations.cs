using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AppDictionaries.Infrastructure.Persistence;

internal static class Schemas
{
    public const string Dictionaries = "dict";
    public const string Audit = "audit";
}

internal sealed class DictionaryConfiguration : IEntityTypeConfiguration<Dictionary>
{
    public void Configure(EntityTypeBuilder<Dictionary> b)
    {
        b.ToTable("Dictionary", Schemas.Dictionaries);
        b.HasKey(d => d.Id);
        b.Property(d => d.Id).ValueGeneratedNever();
        b.Property(d => d.Code).HasMaxLength(100).IsRequired();
        b.Property(d => d.Name).HasMaxLength(200).IsRequired();
        b.Property(d => d.Description).HasMaxLength(2000);
        b.Property(d => d.OwnerUserId).HasMaxLength(200).IsRequired();
        b.Property(d => d.CreatedBy).HasMaxLength(200).IsRequired();
        b.Property(d => d.UpdatedBy).HasMaxLength(200).IsRequired();
        b.Property(d => d.SourceType).HasConversion<byte>();
        b.Property(d => d.RowVersion).IsRowVersion();

        // NULL w indeksie unikalnym SQL Server jest traktowany jak wartość – działa także dla słowników globalnych.
        b.HasIndex(d => new { d.Code, d.ParentModuleId, d.ModuleId }).IsUnique().HasDatabaseName("UX_Dictionary_Code_Scope");
        b.HasIndex(d => d.ParentDictionaryId);
        b.HasIndex(d => d.OwnerUserId);

        b.HasOne<Dictionary>().WithMany().HasForeignKey(d => d.ParentDictionaryId).OnDelete(DeleteBehavior.Restrict);

        b.HasMany(d => d.Versions).WithOne().HasForeignKey(v => v.DictionaryId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(d => d.Permissions).WithOne().HasForeignKey(p => p.DictionaryId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(d => d.TokenGrants).WithOne().HasForeignKey(g => g.DictionaryId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(d => d.Versions).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Navigation(d => d.Permissions).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Navigation(d => d.TokenGrants).UsePropertyAccessMode(PropertyAccessMode.Field);

        b.Ignore(d => d.Scope);
        b.Ignore(d => d.PublishedVersion);
        b.Ignore(d => d.Draft);
        b.Ignore(d => d.DomainEvents);
    }
}

internal sealed class DictionaryVersionConfiguration : IEntityTypeConfiguration<DictionaryVersion>
{
    public void Configure(EntityTypeBuilder<DictionaryVersion> b)
    {
        b.ToTable("DictionaryVersion", Schemas.Dictionaries);
        b.HasKey(v => v.Id);
        b.Property(v => v.Id).ValueGeneratedNever();
        b.Property(v => v.Version).HasConversion(v => v.ToString(), s => SemanticVersion.Parse(s)).HasMaxLength(32);
        b.Property(v => v.BasedOnVersion).HasConversion(v => v.ToString(), s => SemanticVersion.Parse(s)).HasMaxLength(32);
        b.Property(v => v.Status).HasConversion<byte>();
        b.Property(v => v.ChangeNote).HasMaxLength(2000);
        b.Property(v => v.CreatedBy).HasMaxLength(200).IsRequired();
        b.Property(v => v.PublishedBy).HasMaxLength(200);

        // Niezmienniki: maks. jedna wersja opublikowana i jeden draft na słownik.
        b.HasIndex(v => v.DictionaryId, "UX_DictionaryVersion_Published").IsUnique().HasFilter("[Status] = 1");
        b.HasIndex(v => v.DictionaryId, "UX_DictionaryVersion_Draft").IsUnique().HasFilter("[Status] = 0");
        b.HasIndex(v => new { v.DictionaryId, v.Version }).HasDatabaseName("IX_DictionaryVersion_Version");

        b.HasMany(v => v.Entries).WithOne().HasForeignKey(e => e.DictionaryVersionId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(v => v.Entries).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class DictionaryEntryConfiguration : IEntityTypeConfiguration<DictionaryEntry>
{
    public void Configure(EntityTypeBuilder<DictionaryEntry> b)
    {
        b.ToTable("DictionaryEntry", Schemas.Dictionaries);
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.Code).HasMaxLength(100).IsRequired();
        b.Property(e => e.Label).HasMaxLength(500).IsRequired();
        b.Property(e => e.Description).HasMaxLength(2000);
        b.Property(e => e.AttributesJson).HasColumnName("Attributes");
        b.HasIndex(e => new { e.DictionaryVersionId, e.Code }).IsUnique().HasDatabaseName("UX_DictionaryEntry_Version_Code");
        b.HasIndex(e => new { e.DictionaryVersionId, e.ParentEntryKey }).HasDatabaseName("IX_DictionaryEntry_Version_ParentEntryKey");
    }
}

internal sealed class DictionaryPermissionConfiguration : IEntityTypeConfiguration<DictionaryPermission>
{
    public void Configure(EntityTypeBuilder<DictionaryPermission> b)
    {
        b.ToTable("DictionaryPermission", Schemas.Dictionaries);
        b.HasKey(p => p.Id);
        b.Property(p => p.Id).ValueGeneratedNever();
        b.Property(p => p.PrincipalType).HasConversion<byte>();
        b.Property(p => p.PrincipalId).HasMaxLength(200).IsRequired();
        b.Property(p => p.Rights).HasConversion<int>();
        b.Property(p => p.GrantedBy).HasMaxLength(200).IsRequired();
        b.HasIndex(p => new { p.DictionaryId, p.PrincipalType, p.PrincipalId }).IsUnique();
        b.HasIndex(p => new { p.PrincipalType, p.PrincipalId });
    }
}

internal sealed class DictionaryTokenGrantConfiguration : IEntityTypeConfiguration<DictionaryTokenGrant>
{
    public void Configure(EntityTypeBuilder<DictionaryTokenGrant> b)
    {
        b.ToTable("DictionaryTokenGrant", Schemas.Dictionaries);
        b.HasKey(g => g.Id);
        b.Property(g => g.Id).ValueGeneratedNever();
        b.Property(g => g.Rights).HasConversion<int>();
        b.Property(g => g.GrantedBy).HasMaxLength(200).IsRequired();
        b.HasIndex(g => new { g.DictionaryId, g.ApiTokenId }).IsUnique();
        b.HasIndex(g => g.ApiTokenId);
        b.HasOne<ApiToken>().WithMany().HasForeignKey(g => g.ApiTokenId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ApiTokenConfiguration : IEntityTypeConfiguration<ApiToken>
{
    public void Configure(EntityTypeBuilder<ApiToken> b)
    {
        b.ToTable("ApiToken", Schemas.Dictionaries);
        b.HasKey(t => t.Id);
        b.Property(t => t.Id).ValueGeneratedNever();
        b.Property(t => t.Name).HasMaxLength(200).IsRequired();
        b.Property(t => t.Prefix).HasMaxLength(16).IsRequired();
        b.Property(t => t.KeyHash).HasMaxLength(128).IsRequired();
        b.Property(t => t.CreatedBy).HasMaxLength(200).IsRequired();
        b.HasIndex(t => t.Prefix).IsUnique();
        b.HasIndex(t => t.ParentModuleId).IsUnique();
        b.Ignore(t => t.IsActive);
        b.Ignore(t => t.DomainEvents);
    }
}

internal sealed class ImportSourceConfiguration(AppDictionaries.Infrastructure.Imports.ImportConfigurationProtector? protector = null)
    : IEntityTypeConfiguration<ImportSource>
{
    public void Configure(EntityTypeBuilder<ImportSource> b)
    {
        b.ToTable("ImportSource", Schemas.Dictionaries);
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Property(s => s.ProviderType).HasMaxLength(50).IsRequired();

        // Konfiguracja i mapowanie szyfrowane „przez konwerter” – zawsze trafiają do bazy zaszyfrowane (DataProtection).
        var cfg = b.Property(s => s.ConfigurationJson).HasColumnName("Configuration").IsRequired();
        var map = b.Property(s => s.MappingJson).HasColumnName("Mapping").IsRequired();
        if (protector is not null)
        {
            cfg.HasConversion(v => protector.Protect(v), v => protector.Unprotect(v));
            map.HasConversion(v => protector.Protect(v), v => protector.Unprotect(v));
        }
        b.Property(s => s.CronExpression).HasMaxLength(100).IsRequired();
        b.Property(s => s.PublishMode).HasConversion<byte>();
        b.Property(s => s.LastStatus).HasConversion<byte?>();
        b.HasIndex(s => s.DictionaryId).IsUnique();
        b.HasOne<Dictionary>().WithMany().HasForeignKey(s => s.DictionaryId).OnDelete(DeleteBehavior.Cascade);
        b.Ignore(s => s.DomainEvents);
    }
}

internal sealed class ImportRunConfiguration : IEntityTypeConfiguration<ImportRun>
{
    public void Configure(EntityTypeBuilder<ImportRun> b)
    {
        b.ToTable("ImportRun", Schemas.Dictionaries);
        b.HasKey(r => r.Id);
        b.Property(r => r.Id).ValueGeneratedNever();
        b.Property(r => r.Status).HasConversion<byte>();
        b.Property(r => r.Error).HasMaxLength(4000);
        b.HasIndex(r => new { r.ImportSourceId, r.StartedAt });
        b.HasOne<ImportSource>().WithMany().HasForeignKey(r => r.ImportSourceId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> b)
    {
        b.ToTable("AuditEvent", Schemas.Audit);
        b.HasKey(a => a.Id);
        b.Property(a => a.Id).UseIdentityColumn();
        b.Property(a => a.AggregateType).HasMaxLength(100).IsRequired();
        b.Property(a => a.EventType).HasMaxLength(200).IsRequired();
        b.Property(a => a.DictionaryVersion).HasMaxLength(32);
        b.Property(a => a.Payload).IsRequired();
        b.Property(a => a.UserId).HasMaxLength(200).IsRequired();
        b.Property(a => a.UserName).HasMaxLength(200);
        b.Property(a => a.CorrelationId).HasMaxLength(64);
        b.HasIndex(a => a.EventId).IsUnique();
        b.HasIndex(a => new { a.AggregateId, a.Id }).HasDatabaseName("IX_AuditEvent_Aggregate");
    }
}
