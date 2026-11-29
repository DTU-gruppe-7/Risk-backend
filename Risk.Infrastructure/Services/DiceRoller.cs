using System.Security.Cryptography;
using Risk.Application.Interfaces.Services;

namespace Risk.Infrastructure.Services;

public class DiceRoller : IDiceRoller
{
    public IReadOnlyList<int> Roll(int count)
    {
        if (count <= 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Must roll at least 1 die.");

        var results = new int[count];
        for (int i = 0; i < count; i++)
        {
            // Returns integers from 1 to 6 without bias (7 is exclusive)
            results[i] = RandomNumberGenerator.GetInt32(1, 7);
        }

        return results;
    }
}
