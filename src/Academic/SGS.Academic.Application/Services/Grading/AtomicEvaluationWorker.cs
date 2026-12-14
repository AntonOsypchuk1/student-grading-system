using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SGS.DbContext.Data;
using SGS.Domain.Entities;

namespace SGS.Application.Services.Grading;

/// <summary>One sequential worker in the single-instance Academic MVP.</summary>
public sealed class AtomicEvaluationWorker(IServiceScopeFactory scopes, ILogger<AtomicEvaluationWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Running jobs may already have spent money. Never put them back in the queue.
        await RecoverAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            Guid? id = await ClaimAsync(stoppingToken);
            if (!id.HasValue)
            {
                await Task.Delay(PollInterval, stoppingToken);
                continue;
            }

            await ExecuteClaimedAsync(id.Value, stoppingToken);
        }
    }

    private async Task RecoverAsync(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var jobs = await db.AtomicEvaluationJobs.Where(j => j.Status == AtomicEvaluationStatus.Running ||
            j.Status == AtomicEvaluationStatus.CancellationRequested).ToListAsync(token);
        foreach (var job in jobs)
        {
            job.Finish(AtomicEvaluationStatus.Interrupted, "host_interrupted_usage_unknown");
        }

        await db.SaveChangesAsync(token);
    }

    private async Task<Guid?> ClaimAsync(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = await db.AtomicEvaluationJobs.Where(j => j.Status == AtomicEvaluationStatus.Queued)
            .OrderBy(j => j.CreatedAtUtc).ThenBy(j => j.Id).FirstOrDefaultAsync(token);
        if (job is null)
        {
            return null;
        }

        job.Start();
        try
        {
            await db.SaveChangesAsync(token);
            return job.Id;
        }
        catch (DbUpdateConcurrencyException)
        {
            // A concurrent cancellation may win the claim. No external call has occurred.
            return null;
        }
    }

    private async Task ExecuteClaimedAsync(Guid id, CancellationToken stoppingToken)
    {
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        execution.CancelAfter(TimeSpan.FromMinutes(16));
        using var monitorStop = new CancellationTokenSource();
        var monitor = ObserveCancellationAsync(id, execution, monitorStop.Token);
        AtomicEvaluationOutcome outcome;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var processor = scope.ServiceProvider.GetRequiredService<AtomicEvaluationProcessor>();
            outcome = await processor.ExecuteAsync(id, execution.Token);
        }
        catch (Exception ex)
        {
            // Do not log model content, student evidence, provider credentials or RPC details.
            logger.LogWarning("Atomic evaluation {JobId} stopped ({ExceptionType})", id, ex.GetType().Name);
            outcome = stoppingToken.IsCancellationRequested || execution.IsCancellationRequested || ex is DbUpdateConcurrencyException
                ? new(AtomicEvaluationStatus.Interrupted, "execution_interrupted_usage_unknown")
                : new(AtomicEvaluationStatus.Failed, ex is RpcException ? "rpc_failed_usage_unknown" : "evaluation_failed");
        }
        finally
        {
            await monitorStop.CancelAsync();
            await monitor;
        }

        // Save terminal status even when a caller or the host cancels. If the database is
        // unavailable, stop the worker/host rather than replay an ambiguously completed RPC.
        using var completion = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await FinishAsync(id, outcome, completion.Token);
    }

    private async Task ObserveCancellationAsync(Guid id, CancellationTokenSource execution, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                bool running = await db.AtomicEvaluationJobs.AnyAsync(j => j.Id == id && j.Status == AtomicEvaluationStatus.Running, stop);
                if (!running)
                {
                    await execution.CancelAsync();
                    return;
                }

                await Task.Delay(PollInterval, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogWarning("Cancellation monitor for {JobId} stopped ({ExceptionType})", id, ex.GetType().Name);
            await execution.CancelAsync();
        }
    }

    private async Task FinishAsync(Guid id, AtomicEvaluationOutcome outcome, CancellationToken token)
    {
        // Retry only the database completion on a racing cancellation, never the grading RPC.
        for (int attempt = 0; ; attempt++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var job = await db.AtomicEvaluationJobs.SingleAsync(j => j.Id == id, token);
            job.Finish(outcome.Status, outcome.FailureCode, outcome.ResponsePayload);
            try
            {
                await db.SaveChangesAsync(token);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
            }
        }
    }
}
