using Risk.Application.Common;
using Risk.Application.Games;
using Risk.Domain.Entities;
using Risk.Domain.Exceptions;
using Risk.Domain.Map;
using Risk.Tests.Domain;

namespace Risk.Tests.Application;

public class GameConclusionServiceTests
{
    private static readonly MapGraph Map = ClassicMap.Graph;

    private readonly Guid _host = Guid.NewGuid();
    private readonly Guid _blueUser = Guid.NewGuid();
    private readonly FakeGameRepository _games = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeCurrentUser _currentUser;
    private readonly GameService _gameService;

    public GameConclusionServiceTests()
    {
        _currentUser = new FakeCurrentUser(_host);
        var access = new GameAccess(_games, _currentUser);
        var fogOfWar = new FogOfWar(_currentUser, new FakeMapRepository());
        var bonusCards = new FakeBonusCardRepository();
        _gameService = new GameService(
            _games,
            new FakeMapRepository(),
            new GameDeckSetup(bonusCards, new FakeMissionCardRepository()),
            _unitOfWork,
            _currentUser,
            access,
            fogOfWar,
            new GameResponses(fogOfWar, new ForcedCardTradeGuard(bonusCards)));
    }

    /// <summary>The host plays red against blue, and red has won.</summary>
    private Game CreateWonGame(bool hostPlays = true)
    {
        var game = new Game(_host);
        var red = game.AddPlayer(hostPlays ? _host : Guid.NewGuid(), "red");
        game.AddPlayer(_blueUser, "blue");
        game.StartInJoinOrder(Map);
        game.DeclareWinner(red.Id);
        _games.Add(game);
        return game;
    }

    [Fact]
    public async Task The_game_is_finished_when_both_players_have_seen_the_result()
    {
        var game = CreateWonGame();

        await _gameService.AcknowledgeResultAsync(game.Id);
        Assert.Equal(GameState.Concluding, game.State);

        _currentUser.UserId = _blueUser;
        await _gameService.AcknowledgeResultAsync(game.Id);

        Assert.Equal(GameState.Finished, game.State);
        Assert.Equal(2, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task A_host_who_only_watches_is_not_waited_for()
    {
        var game = CreateWonGame(hostPlays: false);

        await _gameService.AcknowledgeResultAsync(game.Id);

        Assert.Equal(GameState.Concluding, game.State);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task The_result_of_a_running_game_cannot_be_seen()
    {
        var game = new Game(_host);
        game.AddPlayer(_host, "red");
        game.AddPlayer(_blueUser, "blue");
        game.StartInJoinOrder(Map);
        _games.Add(game);

        await Assert.ThrowsAsync<BusinessRuleException>(() => _gameService.AcknowledgeResultAsync(game.Id));
    }

    [Fact]
    public async Task Only_games_won_a_day_ago_are_finished_by_the_timeout()
    {
        var old = CreateWonGame();
        var recent = CreateWonGame();
        var service = new GameConclusionService(_games, _unitOfWork);
        var now = old.EndedAt!.Value + Game.ConclusionTimeout;

        // A second before a day has passed, nothing is finished yet.
        var finished = await service.FinishExpiredAsync(now - TimeSpan.FromSeconds(1));
        Assert.Equal(0, finished);
        Assert.Equal(0, _unitOfWork.SaveCount);

        finished = await service.FinishExpiredAsync(recent.EndedAt!.Value + Game.ConclusionTimeout);

        Assert.Equal(GameState.Finished, old.State);
        Assert.Equal(GameState.Finished, recent.State);
        Assert.Equal(2, finished);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }
}
