using LinxUniverse.Auth;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAIL: " + message);
}

using var connection = new SqliteConnection("Data Source=:memory:");
await connection.OpenAsync();
var options = new DbContextOptionsBuilder<LinxUserDBContext<LinxUser>>().UseSqlite(connection).Options;
using var db = new LinxUserDBContext<LinxUser>(options);
await db.Database.EnsureCreatedAsync();
db.LinxRoles.Add(new LinxRole { Id = "operator-role", RoleName = "操作员" });
await db.SaveChangesAsync();
var manager = new UserManager<LinxUser>(db, NullLogger<UserManager<LinxUser>>.Instance);
var createMethod = manager.GetType().GetMethod("CreateWithRoleAsync");
var findMethod = manager.GetType().GetMethod("FindByPasswordAsync");
Check(createMethod != null && findMethod != null, "RFID user-management methods are missing");
var create = createMethod.CreateDelegate<Func<LinxUser, string, Task<LinxIdentityResult>>>(manager);
var find = findMethod.CreateDelegate<Func<string, Task<LinxUser>>>(manager);

var user = new LinxUser { UserName = " Alice ", Password = " CARD-001 " };
Check((await create(user, "操作员")).IsSuccess, "user and role should be created together");
Check((await find(" CARD-001 "))?.UserName == "Alice", "RFID lookup should find the saved user");
Check((await manager.GetUserRolesAsync(user)).SequenceEqual(new[] { "操作员" }), "saved role should be readable");
Check(await find("unknown") == null && await find(" ") == null, "unknown and blank cards must not log in");
Check(!(await create(new LinxUser { UserName = "Alice", Password = "CARD-002" }, "操作员")).IsSuccess,
    "duplicate usernames must fail");
Check(!(await create(new LinxUser { UserName = "Bob", Password = "CARD-001" }, "操作员")).IsSuccess,
    "duplicate RFID cards must fail");
Check(!(await create(new LinxUser { UserName = "Bob", Password = "CARD-002" }, "missing-role")).IsSuccess,
    "unknown roles must fail without creating a user");
Check(!(await create(new LinxUser { UserName = " ", Password = "CARD-002" }, "操作员")).IsSuccess,
    "blank usernames must fail");
Check(await db.LinxUsers.CountAsync() == 1 && await db.LinxUserRoles.CountAsync() == 1,
    "rejected requests must not leave user or role records");

await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_role BEFORE INSERT ON LinxUserRoles BEGIN SELECT RAISE(ABORT, 'simulated role write failure'); END;");
Check(!(await create(new LinxUser { UserName = "Bob", Password = "CARD-002" }, "操作员")).IsSuccess,
    "database failure should be reported");
Check(await db.LinxUsers.CountAsync() == 1, "failed role insert must roll back the user insert");
await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_role;");
await db.SaveChangesAsync();
Check(await db.LinxUsers.CountAsync() == 1, "failed entries must not leak into the next save");
Console.WriteLine("PASS: RFID lookup, user creation, roles, duplicate rejection and rollback");
