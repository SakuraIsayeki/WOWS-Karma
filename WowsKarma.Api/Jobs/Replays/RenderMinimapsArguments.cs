namespace WowsKarma.Api.Jobs;

internal sealed record RenderMinimapsArguments(DateTime? Start, DateTime? End, bool Force);
