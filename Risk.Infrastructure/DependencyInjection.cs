using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using Risk.Application.Interfaces;
using Risk.Application.Interfaces.Repository;
using Risk.Application.Interfaces.Services;
using Risk.Infrastructure.Email;
using Risk.Infrastructure.Identity;
using Risk.Infrastructure.Persistence;
using Risk.Infrastructure.Repositories;
using Risk.Infrastructure.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Risk.Application.Auth;

namespace Risk.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Database
        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(ConnectionStringForApi(
                configuration.GetConnectionString("Default"),
                configuration.GetValue("Database:MaxPoolSize", 20))));
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        // Identity
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                // NIST SP 800-63B: at least 15 characters for a single factor and no composition rules.
                options.Password.RequiredLength = 15;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddRoles<ApplicationRole>()
            .AddPasswordValidator<CommonPasswordValidator>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders()
            .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.ProviderName);
        // Tokens for the links in the mails (AddDefaultTokenProviders above). They are encrypted with
        // the DataProtection keys below. Reset links use their own provider.
        services.Configure<IdentityOptions>(options =>
            options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.ProviderName);
        // Confirmation links (the default provider) work for 24 hours, reset links for 1 hour.
        services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(24));
        // OWASP: at least 210,000 iterations for PBKDF2-HMAC-SHA512, which Identity uses. The default is 100,000.
        services.Configure<PasswordHasherOptions>(options => options.IterationCount = 210_000);
        services.AddScoped<IIdentityService, IdentityService>();
        services.AddSingleton<AuthMetrics>();

        // DataProtection keys in the database, so they survive deploys and work with read-only containers
        services.AddDataProtection()
            .SetApplicationName("Risk")
            .PersistKeysToDbContext<AppDbContext>();

        // JWT token generation
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddSingleton(sp =>
            new AuthTokenSettings(sp.GetRequiredService<IOptions<JwtOptions>>().Value.RefreshTokenLifetime));

        // Email: an in-memory queue + the provider chosen in Email:Provider. Program.cs checks the configuration at startup.
        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName));
        services.AddSingleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>();
        services.AddSingleton<EmailQueue>();
        services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<EmailQueue>());
        if (configuration[$"{EmailOptions.SectionName}:Provider"] == EmailOptions.BrevoProvider)
            services.AddHttpClient<IEmailTransport, BrevoEmailTransport>((sp, http) =>
            {
                http.BaseAddress = sp.GetRequiredService<IOptions<EmailOptions>>().Value.Brevo.BaseAddress;
                http.Timeout = TimeSpan.FromSeconds(15);
            });
        else
            services.AddSingleton<IEmailTransport, SmtpEmailTransport>();
        services.AddSingleton(sp =>
        {
            var email = sp.GetRequiredService<IOptions<EmailOptions>>().Value;
            return new AuthEmailSettings(email.PublicUrl, TimeSpan.FromSeconds(email.CooldownSeconds));
        });

        // Repositories
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IGameRepository, GameRepository>();
        services.AddScoped<IMapRepository, MapRepository>();
        services.AddScoped<IBonusCardRepository, BonusCardRepository>();
        services.AddScoped<IMissionCardRepository, MissionCardRepository>();

        services.AddSingleton<IDiceRoller, DiceRoller>();

        return services;
    }

    /// <summary>
    /// Tunes the API's connection for a small server (1 vCPU, 256–512 MiB for the database).
    /// <list type="bullet">
    /// <item><b>jit=off</b>: JIT helps large analytical queries, but costs 100+ ms to compile per
    /// run, and the API's queries take under 1 ms. Too high a cost estimate made Postgres
    /// JIT-compile TurnTimeoutWorker's query every second (task 26).</item>
    /// <item><b>Maximum Pool Size</b>: Npgsql's default is 100, but Postgres has only 97 free connections,
    /// and on one CPU more concurrent connections give no more throughput. In the stress test (task 14)
    /// a pool of 20 raised the limit from about 75 to over 100 lobby loads per second, and
    /// the errors about missing connections went away (task 27).</item>
    /// </list>
    /// </summary>
    internal static string? ConnectionStringForApi(string? connectionString, int maxPoolSize)
    {
        if (string.IsNullOrEmpty(connectionString))
            return connectionString;

        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = maxPoolSize,
        };
        builder.Options = string.Join(' ', builder.Options, "-c jit=off").Trim();
        return builder.ConnectionString;
    }
}
