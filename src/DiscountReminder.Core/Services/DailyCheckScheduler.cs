using DiscountReminder.Core.Storage;

namespace DiscountReminder.Core.Services;

public sealed class DailyCheckScheduler : IDisposable
{
    private readonly PriceCheckService _checkService;
    private readonly DiscountRepository _repo;
    private readonly SemaphoreSlim _runGate = new(1, 1);
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    public DailyCheckScheduler(PriceCheckService checkService, DiscountRepository repo)
    {
        _checkService = checkService;
        _repo = repo;
    }

    public void Start(TimeSpan? startupDelay = null)
    {
        StopLoop();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var initialDelay = startupDelay ?? TimeSpan.FromSeconds(10);

        _loopTask = Task.Run(async () =>
        {
            try
            {
                if (initialDelay > TimeSpan.Zero)
                {
                    await Task.Delay(initialDelay, ct);
                }

                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        await RunDueCheckNowAsync(ct);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        break;
                    }
                    catch
                    {
                        // Keep scheduler alive after transient failures
                    }

                    var sleep = TimeSpan.FromHours(24);
                    try
                    {
                        var settings = await _repo.GetSettingsAsync(ct);
                        sleep = TimeSpan.FromHours(Math.Max(1, settings.CheckIntervalHours));
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        break;
                    }
                    catch
                    {
                        // Fallback to 24h if settings read fails transiently
                    }

                    await Task.Delay(sleep, ct);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown or reschedule
            }
        }, ct);
    }

    public async Task RunDueCheckNowAsync(CancellationToken ct = default)
    {
        if (!await _runGate.WaitAsync(0, ct))
        {
            return;
        }

        try
        {
            await _checkService.CheckDueItemsAsync(forceAll: false, ct: ct);
        }
        finally
        {
            _runGate.Release();
        }
    }

    public void Reschedule()
    {
        if (_cts is not null && !_cts.IsCancellationRequested)
        {
            Start(startupDelay: TimeSpan.FromSeconds(2));
        }
    }

    private void StopLoop()
    {
        if (_cts is not null)
        {
            _cts.Cancel();
            _cts.Dispose();
            _cts = null;
        }
    }

    public void Dispose()
    {
        StopLoop();
    }
}
