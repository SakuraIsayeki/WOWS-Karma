using DSharpPlus.Entities;
using WowsKarma.Common;

namespace WowsKarma.Api.Services.Discord;

public sealed class PostWebhookService : WebhookService
{
	public PostWebhookService(IConfiguration configuration) : base(configuration)
	{
		foreach (string webhookLink in configuration.GetSection($"Discord:Webhooks:{Startup.ApiRegion.ToRegionString()}:Posts").Get<string[]>() ?? [])
		{
			Client.AddWebhookAsync(new(webhookLink)).GetAwaiter().GetResult();
		}
	}


	public async Task SendAsync(DiscordEmbedBuilder embed)
	{
		embed.Footer = GetDefaultFooter();
		await Client.BroadcastMessageAsync(GetCurrentRegionWebhookBuilder().AddEmbed(embed));
	}
	private static string GetFlairValueString(bool? value) => value switch
	{
		true => "Positive",
		false => "Negative",
		null or _ => "Neutral"
	};

	internal static DiscordEmbedBuilder AddPostContent(DiscordEmbedBuilder embed, PlayerPostDTO post)
	{
		embed.Description = post.Content;
		PostFlairsParsed? parsedFlairs = post.Flairs.ParseFlairsEnum();

		embed.AddField("Performance", GetFlairValueString(parsedFlairs?.Performance), true);
		embed.AddField("Teamplay", GetFlairValueString(parsedFlairs?.Teamplay), true);
		embed.AddField("Courtesy", GetFlairValueString(parsedFlairs?.Courtesy), true);

		if (post.SupportTicketStatus.HasTicket)
		{
			embed.AddField("CS Ticket ID", $"`{post.SupportTicketStatus.TicketId:D}`");
		}
		
		return embed;
	}
}