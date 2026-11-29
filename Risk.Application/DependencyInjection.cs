
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Risk.Application.Gameplay;
using Risk.Application.Auth;
using Risk.Application.Cards;
using Risk.Application.Common;
using Risk.Application.Games;
using Risk.Application.Interfaces;
using Risk.Application.Map;
using Risk.Application.Players;
using Risk.Application.Realtime;
using Risk.Application.Territories;
using Risk.Application.Users;

namespace Risk.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<GameAccess>();

        services.AddScoped<CombatService>();
        services.AddScoped<TurnService>();
        services.AddScoped<GameResponses>();
        services.AddScoped<ForcedCardTradeGuard>();
        services.AddScoped<ConquestResolver>();
        services.AddScoped<GameDeckSetup>();
        services.AddScoped<FogOfWar>();
        services.AddScoped<AuthService>();
        services.AddScoped<AccountEmailService>();
        services.AddSingleton<EmailThrottle>();
        services.AddScoped<UserService>();
        services.AddScoped<GameService>();
        services.AddScoped<PlayerService>();
        services.AddScoped<TerritoryService>();
        services.AddScoped<MapService>();
        services.AddScoped<BonusCardService>();
        services.AddScoped<MissionCardService>();
        services.AddScoped<TurnTimeoutService>();
        services.AddScoped<GameUpdatePublisher>();
        services.AddScoped<LobbyUpdatePublisher>();
        services.AddScoped<IDomainEventDispatcher, RealtimeEventDispatcher>();
        services.AddScoped<AttackRollFeed>();
        services.AddScoped<TerritorySelectionService>();


        return services;
    }
}
