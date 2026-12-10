using System.Net.Http;

namespace TrayScanStandard.Service;

public static class VmApiStartup
{
    public static async Task WaitUntilReadyAsync(Uri endpoint, TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
        while (!deadline.IsCancellationRequested)
        {
            try
            {
                using var response = await client.GetAsync(endpoint,
                    HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) { }
            catch (OperationCanceledException) { }

            try
            {
                await Task.Delay(100, deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
        }
        throw new TimeoutException($"算法服务启动超时：{endpoint}");
    }
}
