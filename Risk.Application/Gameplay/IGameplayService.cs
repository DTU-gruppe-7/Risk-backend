
namespace Risk.Application.Gameplay;

public interface IGameplayService
{
    Task<AttackResultDto> AttackAsync(AttackDto dto, CancellationToken cancellationToken = default);
    Task<BlitzResultDto> BlitzAttackAsync(BlitzAttackDto dto, CancellationToken cancellationToken = default);
    Task CompleteConquestAsync(CompleteConquestDto dto, CancellationToken cancellationToken = default);
}
