using LinxUniverse.DI;

static void Check(bool condition, string message) { if (!condition) throw new Exception("FAIL: " + message); }
var cache = new CacheService();
var first = cache.Token;
cache.Cancel();
Check(first.IsCancellationRequested && !cache.Token.IsCancellationRequested, "cache invalidation creates a fresh generation");
cache.Dispose();
Check(cache.Token.IsCancellationRequested, "late shutdown token access must remain safe and canceled after Dispose");
cache.Stop(); cache.Cancel(); cache.Dispose();
Check(cache.Token.IsCancellationRequested, "late Stop/Cancel cannot restart a disposed service");
for (var run = 0; run < 100; run++)
{
    var racing = new CacheService();
    await Task.WhenAll(Task.Run(() => { for (var i = 0; i < 1000; i++) _ = racing.Token.IsCancellationRequested; }),
        Task.Run(() => { racing.Stop(); racing.Dispose(); racing.Stop(); racing.Cancel(); }));
    Check(racing.Token.IsCancellationRequested, "read/dispose race must retain canceled token");
}
Console.WriteLine("PASS: generation invalidation, token access after disposal, idempotent stop/dispose and concurrent shutdown");
