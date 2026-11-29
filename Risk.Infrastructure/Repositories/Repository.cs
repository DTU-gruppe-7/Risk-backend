using Microsoft.EntityFrameworkCore;
using Risk.Infrastructure.Persistence;

namespace Risk.Infrastructure.Repositories;

/// <summary>The EF Core plumbing the repositories share. Each repository exposes only what its interface asks for.</summary>
public abstract class Repository<T>(AppDbContext context) where T : class
{
    protected readonly AppDbContext _context = context;
    protected readonly DbSet<T> _dbSet = context.Set<T>();

    public void Add(T entity) => _dbSet.Add(entity);
}
