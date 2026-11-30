using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core;

public class KapwaDbContext(DbContextOptions<KapwaDbContext> options) : DbContext(options)
{
}