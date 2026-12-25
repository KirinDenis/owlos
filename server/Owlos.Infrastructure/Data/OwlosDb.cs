using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Owlos.Domain;

namespace Owlos.Infrastructure.Data;

/// <summary>
/// The database (README.md 1): Entity Framework Core over PostgreSQL. Every
/// table and column is named here, in the database's own snake_case, so the
/// schema reads the same in psql as in the code. The domain's types are
/// mapped as they are; three bookkeeping tables have row classes of their
/// own (Data\*Row.cs). The schema changes only through EF migrations
/// (Data\Migrations, made with `dotnet ef migrations add` - README.md 7),
/// applied at start by DatabaseStartup.
/// </summary>
public sealed class OwlosDb : DbContext
{
    public OwlosDb(DbContextOptions<OwlosDb> options)
        : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<IdentityRow> Identities => Set<IdentityRow>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<OneTimeToken> Tokens => Set<OneTimeToken>();
    public DbSet<Ban> Bans => Set<Ban>();
    public DbSet<ActivityEvent> Activity => Set<ActivityEvent>();
    public DbSet<AdminTotpRow> AdminTotp => Set<AdminTotpRow>();
    public DbSet<LoginLockRow> LoginLocks => Set<LoginLockRow>();
    public DbSet<Thing> Things => Set<Thing>();
    public DbSet<ThingProperty> ThingProperties => Set<ThingProperty>();
    public DbSet<Reading> Readings => Set<Reading>();
    public DbSet<ThingLink> Links => Set<ThingLink>();
    public DbSet<Dashboard> Dashboards => Set<Dashboard>();
    public DbSet<Screen> Screens => Set<Screen>();
    public DbSet<FirmwareBuild> FirmwareBuilds => Set<FirmwareBuild>();
    public DbSet<FirmwareUpdate> FirmwareUpdates => Set<FirmwareUpdate>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        MapUsers(model.Entity<User>());
        MapIdentities(model.Entity<IdentityRow>());
        MapSessions(model.Entity<Session>());
        MapTokens(model.Entity<OneTimeToken>());
        MapBans(model.Entity<Ban>());
        MapActivity(model.Entity<ActivityEvent>());
        MapAdminTotp(model.Entity<AdminTotpRow>());
        MapLoginLocks(model.Entity<LoginLockRow>());
        MapThings(model.Entity<Thing>());
        MapThingProperties(model.Entity<ThingProperty>());
        MapReadings(model.Entity<Reading>());
        MapLinks(model.Entity<ThingLink>());
        MapDashboards(model.Entity<Dashboard>());
        MapScreens(model.Entity<Screen>());
        MapFirmwareBuilds(model.Entity<FirmwareBuild>());
        MapFirmwareUpdates(model.Entity<FirmwareUpdate>());
    }

    /// <summary>A person. No e-mail address: only its key (README.md 2). A deleted account has no key.</summary>
    private static void MapUsers(EntityTypeBuilder<User> e)
    {
        e.ToTable("users", t =>
        {
            t.HasCheckConstraint("users_role", "role IN ('user', 'admin')");
            t.HasCheckConstraint("users_state", "state IN ('active', 'blocked', 'deleted')");
        });
        e.HasKey(u => u.Id);
        e.Property(u => u.Id).HasColumnName("id").ValueGeneratedNever();
        e.Property(u => u.EmailKey).HasColumnName("email_key");
        e.Property(u => u.EmailVerified).HasColumnName("email_verified");
        e.Property(u => u.Name).HasColumnName("name");
        // "pbkdf2-sha256$<iterations>$<salt>$<hash>"
        e.Property(u => u.PasswordHash).HasColumnName("password_hash");
        e.Property(u => u.Role).HasColumnName("role").HasConversion(r => Names.Of(r), s => Names.ToRole(s));
        e.Property(u => u.State).HasColumnName("state").HasConversion(s => Names.Of(s), s => Names.ToState(s));
        e.Property(u => u.BlockReason).HasColumnName("block_reason");
        e.Property(u => u.Created).HasColumnName("created");
        e.Property(u => u.LastSeen).HasColumnName("last_seen");
        e.HasIndex(u => u.EmailKey).IsUnique().HasFilter("email_key IS NOT NULL").HasDatabaseName("users_email_key");
        e.HasIndex(u => u.LastSeen).HasDatabaseName("users_last_seen");
    }

    private static void MapIdentities(EntityTypeBuilder<IdentityRow> e)
    {
        e.ToTable("identities");
        e.HasKey(i => i.Id);
        e.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
        e.Property(i => i.UserId).HasColumnName("user_id");
        e.Property(i => i.Provider).HasColumnName("provider");
        e.Property(i => i.Subject).HasColumnName("subject");
        e.Property(i => i.Created).HasColumnName("created");
        e.HasOne<User>().WithMany().HasForeignKey(i => i.UserId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(i => new { i.Provider, i.Subject }).IsUnique().HasDatabaseName("identities_provider_subject");
        e.HasIndex(i => i.UserId).HasDatabaseName("identities_user");
    }

    /// <summary>Signed-in browsers: only the SHA-256 of the cookie's token.</summary>
    private static void MapSessions(EntityTypeBuilder<Session> e)
    {
        e.ToTable("sessions", t => t.HasCheckConstraint("sessions_kind", "kind IN ('user', 'admin')"));
        e.HasKey(s => s.Id);
        e.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        e.Property(s => s.UserId).HasColumnName("user_id");
        e.Property(s => s.TokenHash).HasColumnName("token_hash");
        e.Property(s => s.Kind).HasColumnName("kind").HasConversion(k => Names.Of(k), s => Names.ToKind(s));
        e.Property(s => s.Device).HasColumnName("device");
        e.Property(s => s.Address).HasColumnName("address");
        e.Property(s => s.Created).HasColumnName("created");
        e.Property(s => s.LastUsed).HasColumnName("last_used");
        e.Property(s => s.Expires).HasColumnName("expires");
        e.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(s => s.TokenHash).IsUnique().HasDatabaseName("sessions_token_hash");
        e.HasIndex(s => s.UserId).HasDatabaseName("sessions_user");
        e.HasIndex(s => s.Expires).HasDatabaseName("sessions_expires");
    }

    /// <summary>One-time links (verify e-mail, reset password, change e-mail): only the hash; a new address only as its key.</summary>
    private static void MapTokens(EntityTypeBuilder<OneTimeToken> e)
    {
        e.ToTable("tokens", t => t.HasCheckConstraint("tokens_purpose", "purpose IN ('verify_email', 'reset_password', 'change_email')"));
        e.HasKey(t => t.Hash);
        e.Property(t => t.Hash).HasColumnName("hash");
        e.Property(t => t.UserId).HasColumnName("user_id");
        e.Property(t => t.Purpose).HasColumnName("purpose").HasConversion(p => Names.Of(p), s => Names.ToPurpose(s));
        e.Property(t => t.NewEmailKey).HasColumnName("new_email_key");
        e.Property(t => t.Created).HasColumnName("created");
        e.Property(t => t.Expires).HasColumnName("expires");
        e.HasOne<User>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(t => new { t.UserId, t.Purpose }).HasDatabaseName("tokens_user");
        e.HasIndex(t => t.Expires).HasDatabaseName("tokens_expires");
    }

    /// <summary>Blocks of an address (the IP guard) or an account (an admin). Kept after they end: the next one is longer.</summary>
    private static void MapBans(EntityTypeBuilder<Ban> e)
    {
        e.ToTable("bans", t => t.HasCheckConstraint("bans_kind", "kind IN ('ip', 'account')"));
        e.HasKey(b => b.Id);
        e.Property(b => b.Id).HasColumnName("id").ValueGeneratedNever();
        e.Property(b => b.Kind).HasColumnName("kind").HasConversion(k => Names.Of(k), s => Names.ToBan(s));
        e.Property(b => b.Target).HasColumnName("target");
        e.Property(b => b.Reason).HasColumnName("reason");
        e.Property(b => b.Level).HasColumnName("level");
        e.Property(b => b.Created).HasColumnName("created");
        // null: until lifted
        e.Property(b => b.Until).HasColumnName("until");
        e.Property(b => b.Lifted).HasColumnName("lifted");
        e.HasIndex(b => new { b.Kind, b.Target, b.Created }).HasDatabaseName("bans_target");
        e.HasIndex(b => b.Until).HasFilter("lifted IS NULL").HasDatabaseName("bans_active");
    }

    /// <summary>Who did what, when, from where. The address is erased after Privacy:KeepDays.</summary>
    private static void MapActivity(EntityTypeBuilder<ActivityEvent> e)
    {
        e.ToTable("activity");
        e.HasKey(a => a.Id);
        e.Property(a => a.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        e.Property(a => a.UserId).HasColumnName("user_id");
        e.Property(a => a.Kind).HasColumnName("kind");
        e.Property(a => a.At).HasColumnName("at");
        e.Property(a => a.Address).HasColumnName("address");
        e.Property(a => a.Detail).HasColumnName("detail");
        e.HasOne<User>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.SetNull);
        e.HasIndex(a => new { a.UserId, a.At }).HasDatabaseName("activity_user_at");
        e.HasIndex(a => new { a.Kind, a.At }).HasDatabaseName("activity_kind_at");
        e.HasIndex(a => a.At).HasFilter("address IS NOT NULL").HasDatabaseName("activity_address_at");
    }

    private static void MapAdminTotp(EntityTypeBuilder<AdminTotpRow> e)
    {
        e.ToTable("admin_totp");
        e.HasKey(a => a.UserId);
        e.Property(a => a.UserId).HasColumnName("user_id").ValueGeneratedNever();
        e.Property(a => a.Secret).HasColumnName("secret");
        e.Property(a => a.LastStep).HasColumnName("last_step");
        e.Property(a => a.Created).HasColumnName("created");
        e.HasOne<User>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
    }

    private static void MapLoginLocks(EntityTypeBuilder<LoginLockRow> e)
    {
        e.ToTable("login_locks");
        e.HasKey(l => l.Key);
        e.Property(l => l.Key).HasColumnName("key");
        e.Property(l => l.Fails).HasColumnName("fails");
        e.Property(l => l.Since).HasColumnName("since");
        e.Property(l => l.Until).HasColumnName("until");
        e.HasIndex(l => l.Since).HasDatabaseName("login_locks_since");
    }

    /// <summary>
    /// A person's controllers (README.md 6): only the SHA-256 of a thing's
    /// token, its secret only sealed (key_box); its wiring as one jsonb list.
    /// </summary>
    private static void MapThings(EntityTypeBuilder<Thing> e)
    {
        e.ToTable("things");
        e.HasKey(t => t.Id);
        e.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
        e.Property(t => t.OwnerId).HasColumnName("owner_id");
        e.Property(t => t.Name).HasColumnName("name");
        e.Property(t => t.TokenHash).HasColumnName("token_hash");
        e.Property(t => t.KeyBox).HasColumnName("key_box");
        e.Property(t => t.Board).HasColumnName("board");
        e.Property(t => t.Firmware).HasColumnName("firmware");
        e.Property(t => t.Chip).HasColumnName("chip").HasDefaultValue("");
        e.Property(t => t.Mac).HasColumnName("mac").HasDefaultValue("");
        // whose firmware it takes over the air (docs/PROTOCOL.md 12): 22 characters of base64url, "" for none
        e.Property(t => t.Signer).HasColumnName("signer").HasMaxLength(Thing.SignerLength).HasDefaultValue("");
        e.Property(t => t.HelloBoot).HasColumnName("hello_boot").HasDefaultValue(0L);
        e.Property(t => t.HelloCount).HasColumnName("hello_count").HasDefaultValue(0L);
        e.Property(t => t.LastReset).HasColumnName("last_reset").HasDefaultValue("");
        e.Property(t => t.Declared).HasColumnName("declared").HasDefaultValue(Array.Empty<byte>());
        e.Property(t => t.DeclaredCrc).HasColumnName("declared_crc").HasDefaultValue(0L);
        e.Property(t => t.Wiring).HasColumnName("wiring").HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb")
            .HasConversion(JsonColumn.Converter<WiringDevice>(), JsonColumn.Comparer<WiringDevice>());
        e.Property(t => t.WiringCrc).HasColumnName("wiring_crc").HasDefaultValue(0L);
        e.Property(t => t.BoardWiringCrc).HasColumnName("board_wiring_crc").HasDefaultValue(0L);
        e.Property(t => t.Created).HasColumnName("created");
        e.Property(t => t.LastSeen).HasColumnName("last_seen");
        e.Property(t => t.LeftAt).HasColumnName("left_at");
        e.HasOne<User>().WithMany().HasForeignKey(t => t.OwnerId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(t => t.TokenHash).IsUnique().HasDatabaseName("things_token_hash");
        e.HasIndex(t => t.OwnerId).HasDatabaseName("things_owner");
    }

    /// <summary>What each property of a thing reported last, and what a person wants it to be.</summary>
    private static void MapThingProperties(EntityTypeBuilder<ThingProperty> e)
    {
        e.ToTable("thing_properties", t =>
        {
            t.HasCheckConstraint("thing_properties_type", "type IN ('text', 'int', 'float', 'bool')");
            t.HasCheckConstraint("thing_properties_access", "access IN ('read', 'write')");
        });
        e.HasKey(p => new { p.ThingId, p.Driver, p.Name });
        e.Property(p => p.ThingId).HasColumnName("thing_id");
        e.Property(p => p.Driver).HasColumnName("driver");
        e.Property(p => p.Name).HasColumnName("name");
        e.Property(p => p.Type).HasColumnName("type").HasConversion(t => PropertyValue.Of(t), s => Names.ToType(s));
        e.Property(p => p.Access).HasColumnName("access").HasConversion(a => PropertyValue.Of(a), s => Names.ToAccess(s));
        e.Property(p => p.Unit).HasColumnName("unit");
        e.Property(p => p.Value).HasColumnName("value");
        e.Property(p => p.ReportedAt).HasColumnName("reported_at");
        e.Property(p => p.Desired).HasColumnName("desired");
        e.Property(p => p.DesiredAt).HasColumnName("desired_at");
        e.Property(p => p.ReadingAt).HasColumnName("reading_at");
        e.HasOne<Thing>().WithMany().HasForeignKey(p => p.ThingId).OnDelete(DeleteBehavior.Cascade);
    }

    /// <summary>The history of numbers behind the graphs; erased after Things:KeepReadingsDays.</summary>
    private static void MapReadings(EntityTypeBuilder<Reading> e)
    {
        e.ToTable("readings");
        e.HasKey(r => r.Id);
        e.Property(r => r.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        e.Property(r => r.ThingId).HasColumnName("thing_id");
        e.Property(r => r.Driver).HasColumnName("driver");
        e.Property(r => r.Name).HasColumnName("name");
        e.Property(r => r.At).HasColumnName("at");
        e.Property(r => r.Value).HasColumnName("value");
        e.HasOne<Thing>().WithMany().HasForeignKey(r => r.ThingId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(r => new { r.ThingId, r.Driver, r.Name, r.At }).HasDatabaseName("readings_property_at");
        // a screen's graphs of all a thing's numbers: its readings since then, not its whole history
        e.HasIndex(r => new { r.ThingId, r.At }).HasDatabaseName("readings_thing_at");
        e.HasIndex(r => r.At).HasDatabaseName("readings_at");
    }

    /// <summary>When and how each controller was online (docs/ARCHITECTURE.md 5); erased Boards:KeepLinksDays after they ended.</summary>
    private static void MapLinks(EntityTypeBuilder<ThingLink> e)
    {
        e.ToTable("thing_links", t => t.HasCheckConstraint("thing_links_end_reason",
            "end_reason IN ('', '" + string.Join("', '", LinkEnd.All) + "')"));
        e.HasKey(l => l.Id);
        e.Property(l => l.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        e.Property(l => l.ThingId).HasColumnName("thing_id");
        e.Property(l => l.Began).HasColumnName("began");
        e.Property(l => l.LastHeard).HasColumnName("last_heard");
        // null: still open
        e.Property(l => l.Ended).HasColumnName("ended");
        e.Property(l => l.EndReason).HasColumnName("end_reason");
        e.Property(l => l.Boot).HasColumnName("boot");
        e.Property(l => l.Restarted).HasColumnName("restarted");
        e.Property(l => l.Reset).HasColumnName("reset");
        e.Property(l => l.Firmware).HasColumnName("firmware");
        e.Property(l => l.GatewayId).HasColumnName("gateway_id");
        e.Property(l => l.Ssid).HasColumnName("ssid");
        e.Property(l => l.Bssid).HasColumnName("bssid");
        e.Property(l => l.Channel).HasColumnName("channel");
        // its address in its own network; the internet's is never kept
        e.Property(l => l.Ip).HasColumnName("ip");
        e.Property(l => l.Rssi).HasColumnName("rssi");
        e.Property(l => l.Packets).HasColumnName("packets");
        e.Property(l => l.Retries).HasColumnName("retries");
        e.HasOne<Thing>().WithMany().HasForeignKey(l => l.ThingId).OnDelete(DeleteBehavior.Cascade);
        e.HasOne<Thing>().WithMany().HasForeignKey(l => l.GatewayId).OnDelete(DeleteBehavior.SetNull);
        e.HasIndex(l => new { l.ThingId, l.Began }).HasDatabaseName("thing_links_thing_began");
        e.HasIndex(l => l.ThingId).HasFilter("ended IS NULL").HasDatabaseName("thing_links_open");
        e.HasIndex(l => l.Ended).HasDatabaseName("thing_links_ended");
    }

    /// <summary>People's own pages of tiles; the tiles as one jsonb list.</summary>
    private static void MapDashboards(EntityTypeBuilder<Dashboard> e)
    {
        e.ToTable("dashboards");
        e.HasKey(d => d.Id);
        e.Property(d => d.Id).HasColumnName("id").ValueGeneratedNever();
        e.Property(d => d.OwnerId).HasColumnName("owner_id");
        e.Property(d => d.Name).HasColumnName("name");
        e.Property(d => d.Columns).HasColumnName("columns");
        e.Property(d => d.Tiles).HasColumnName("tiles").HasColumnType("jsonb")
            .HasConversion(JsonColumn.Converter<DashboardTile>(), JsonColumn.Comparer<DashboardTile>());
        e.Property(d => d.Created).HasColumnName("created");
        e.Property(d => d.Updated).HasColumnName("updated");
        e.Ignore(d => d.Rows);
        e.HasOne<User>().WithMany().HasForeignKey(d => d.OwnerId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(d => d.OwnerId).HasDatabaseName("dashboards_owner");
    }

    /// <summary>What each display shows: a dashboard of its owner, or (null) the clock.</summary>
    private static void MapScreens(EntityTypeBuilder<Screen> e)
    {
        e.ToTable("screens");
        e.HasKey(s => new { s.ThingId, s.DeviceId });
        e.Property(s => s.ThingId).HasColumnName("thing_id");
        e.Property(s => s.DeviceId).HasColumnName("device_id");
        e.Property(s => s.DashboardId).HasColumnName("dashboard_id");
        e.Property(s => s.TimeZone).HasColumnName("time_zone").HasMaxLength(Screen.MaxTimeZone).HasDefaultValue(Screen.DefaultTimeZone);
        e.Property(s => s.Updated).HasColumnName("updated");
        e.HasOne<Thing>().WithMany().HasForeignKey(s => s.ThingId).OnDelete(DeleteBehavior.Cascade);
        e.HasOne<Dashboard>().WithMany().HasForeignKey(s => s.DashboardId).OnDelete(DeleteBehavior.SetNull);
        e.HasIndex(s => s.DashboardId).HasDatabaseName("screens_dashboard");
    }

    /// <summary>
    /// The firmware the server built (docs/ARCHITECTURE.md 11.4, 11.5): who built what, for which
    /// controller, of which inputs. No foreign key to the controller: the record outlives it.
    /// </summary>
    private static void MapFirmwareBuilds(EntityTypeBuilder<FirmwareBuild> e)
    {
        e.ToTable("firmware_builds", t => t.HasCheckConstraint("firmware_builds_state", "state IN ('queued', 'running', 'done', 'failed')"));
        e.HasKey(b => b.Id);
        e.Property(b => b.Id).HasColumnName("id").ValueGeneratedNever();
        e.Property(b => b.OwnerId).HasColumnName("owner_id");
        e.Property(b => b.ThingId).HasColumnName("thing_id");
        e.Property(b => b.Chip).HasColumnName("chip").HasMaxLength(16);
        // SHA-256 of the sources, the chip, the ESP-IDF version and the screens, in hex
        e.Property(b => b.Key).HasColumnName("key").HasMaxLength(FirmwareBuild.KeyLength);
        e.Property(b => b.Version).HasColumnName("version").HasMaxLength(FirmwareBuild.MaxVersion);
        e.Property(b => b.Commit).HasColumnName("commit").HasMaxLength(FirmwareBuild.MaxCommit);
        e.Property(b => b.Dirty).HasColumnName("dirty");
        e.Property(b => b.State).HasColumnName("state").HasConversion(s => Names.Of(s), s => Names.ToBuildState(s));
        e.Property(b => b.Cached).HasColumnName("cached");
        e.Property(b => b.Size).HasColumnName("size");
        e.Property(b => b.Error).HasColumnName("error").HasMaxLength(FirmwareBuild.MaxError);
        e.Property(b => b.Created).HasColumnName("created");
        e.Property(b => b.Started).HasColumnName("started");
        e.Property(b => b.Finished).HasColumnName("finished");
        e.Ignore(b => b.Over);
        e.HasOne<User>().WithMany().HasForeignKey(b => b.OwnerId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(b => new { b.ThingId, b.Created }).HasDatabaseName("firmware_builds_thing");
        e.HasIndex(b => new { b.OwnerId, b.Created }).HasDatabaseName("firmware_builds_owner");
    }

    /// <summary>The firmware sent over the air, a row per update: kept while its account is, as the builds are.</summary>
    private static void MapFirmwareUpdates(EntityTypeBuilder<FirmwareUpdate> e)
    {
        e.ToTable("firmware_updates", t => t.HasCheckConstraint("firmware_updates_state",
            "state IN ('waiting', 'sending', 'written', 'running', 'went_back', 'refused', 'failed')"));
        e.HasKey(u => u.Id);
        e.Property(u => u.Id).HasColumnName("id").ValueGeneratedNever();
        e.Property(u => u.OwnerId).HasColumnName("owner_id");
        e.Property(u => u.ThingId).HasColumnName("thing_id");
        e.Property(u => u.BuildId).HasColumnName("build_id");
        e.Property(u => u.Version).HasColumnName("version").HasMaxLength(FirmwareBuild.MaxVersion);
        // what the controller ran when it was sent ("from" is a word of SQL's)
        e.Property(u => u.From).HasColumnName("from_version").HasMaxLength(FirmwareBuild.MaxVersion);
        e.Property(u => u.State).HasColumnName("state").HasConversion(s => Names.Of(s), s => Names.ToUpdateState(s));
        e.Property(u => u.Size).HasColumnName("size");
        e.Property(u => u.Sent).HasColumnName("sent");
        e.Property(u => u.Words).HasColumnName("words").HasMaxLength(FirmwareUpdate.MaxWords);
        e.Property(u => u.Created).HasColumnName("created");
        e.Property(u => u.Started).HasColumnName("started");
        e.Property(u => u.Finished).HasColumnName("finished");
        e.Ignore(u => u.Over);
        e.HasOne<User>().WithMany().HasForeignKey(u => u.OwnerId).OnDelete(DeleteBehavior.Cascade);
        e.HasIndex(u => new { u.ThingId, u.Created }).HasDatabaseName("firmware_updates_thing");
    }
}
