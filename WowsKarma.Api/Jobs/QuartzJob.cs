using System.Text.Json;
using Quartz;

namespace WowsKarma.Api.Jobs;

public abstract class QuartzJob<TArguments> : IJob where TArguments : notnull
{
	public async ValueTask Execute(IJobExecutionContext context, CancellationToken ct = default)
	{
		string json = context.JobDetail.JobDataMap.GetString(BackgroundJobQueue.ArgumentsKey)
			?? throw new InvalidOperationException($"Job {context.JobDetail.Key} has no arguments.");
		TArguments arguments = JsonSerializer.Deserialize<TArguments>(json)
			?? throw new InvalidOperationException($"Job {context.JobDetail.Key} has null arguments.");

		await ExecuteAsync(arguments, ct);
	}

	protected abstract Task ExecuteAsync(TArguments arguments, CancellationToken ct);
}
