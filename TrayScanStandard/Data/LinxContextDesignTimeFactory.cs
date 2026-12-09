/*
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace TrayScanStandard.Data
{
    public sealed class LinxContextDesignTimeFactory : IDesignTimeDbContextFactory<LinxContext>
    {
        public LinxContext CreateDbContext(string[] args)
        {
            var configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json")
                .Build();
            var connectionString = configuration.GetConnectionString("LinxContextConnectionSqlite")
                ?? throw new InvalidOperationException("SQLite connection string is missing.");
            var options = new DbContextOptionsBuilder<LinxContext>()
                .UseSqlite(connectionString)
                .Options;

            return new LinxContext(options);
        }
    }
}
*/
