using HydroNet.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace HydroNet.Web.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<DrainNode> Nodes => Set<DrainNode>();
    public DbSet<Reading> Readings => Set<Reading>();
}
