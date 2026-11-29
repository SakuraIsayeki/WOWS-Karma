using System.Text.Json;
using Quartz;

namespace WowsKarma.Api.Jobs;

public sealed class BackgroundJobQueue(ISchedulerFactory schedulerFactory)
{
	internal const string ArgumentsKey = "arguments";

	public static IJobDetail Create<TJob, TArguments>(TArguments arguments)
		where TJob : QuartzJob<TArguments>
		where TArguments : notnull => JobBuilder.Create<TJob>()
			.WithIdentity(Guid.NewGuid().ToString("N"), typeof(TJob).Name)
			.UsingJobData(ArgumentsKey, JsonSerializer.Serialize(arguments))
			.RequestRecovery()
			.Build();

	public async Task EnqueueAsync<TJob, TArguments>(TArguments arguments, CancellationToken ct = default)
		where TJob : QuartzJob<TArguments>
		where TArguments : notnull
	{
		IJobDetail job = Create<TJob, TArguments>(arguments);
		IScheduler scheduler = await schedulerFactory.GetScheduler(ct);
		await scheduler.ScheduleJob(job, CreateTrigger(job), cancellationToken: ct);
	}

	public async Task EnqueueAsync(IReadOnlyCollection<IJobDetail> jobs, CancellationToken ct = default)
	{
		Dictionary<IJobDetail, IReadOnlyCollection<ITrigger>> batch = new(jobs.Count);
		foreach (IJobDetail job in jobs)
		{
			batch.Add(job, [CreateTrigger(job)]);
		}

		IScheduler scheduler = await schedulerFactory.GetScheduler(ct);
		await scheduler.ScheduleJobs(batch, cancellationToken: ct);
	}

	private static ITrigger CreateTrigger(IJobDetail job) => TriggerBuilder.Create()
		.WithIdentity(job.Key.Name, job.Key.Group)
		.ForJob(job)
		.StartNow()
		.Build();
}
