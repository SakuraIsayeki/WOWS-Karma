using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace WowsKarma.Api.Infrastructure.OpenApi;

/// <summary>Describes effective endpoint authorization, including controller rules and anonymous overrides.</summary>
public sealed class AuthenticationOperationTransformer : IOpenApiOperationTransformer
{
	public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
	{
		var metadata = context.Description.ActionDescriptor.EndpointMetadata;
		var authorization = metadata.OfType<IAuthorizeData>().ToArray();
		if (metadata.OfType<IAllowAnonymous>().Any() || authorization.Length == 0)
		{
			return Task.CompletedTask;
		}

		// Separate entries declare that either credential is sufficient.
		operation.Security =
		[
			new() { [new OpenApiSecuritySchemeReference(ApiDocumentation.JwtScheme, context.Document)] = [] },
			new() { [new OpenApiSecuritySchemeReference(ApiDocumentation.CookieScheme, context.Document)] = [] }
		];

		var description = new List<string>();
		if (!string.IsNullOrWhiteSpace(operation.Description))
		{
			description.Add(operation.Description);
		}
		description.Add("Requires a valid regional JWT (bearer header or session cookie).");
		foreach (var rule in authorization)
		{
			if (rule.Roles is { Length: > 0 } roles)
			{
				var names = roles.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
				description.Add($"Requires one of these roles: {string.Join(", ", names.Select(name => $"`{name}`"))}.");
			}
			if (rule.Policy is { Length: > 0 } policy)
			{
				description.Add(policy == RequireNoPlatformBans
					? "Requires an account without a posting ban or an active platform ban."
					: $"Requires the `{policy}` policy.");
			}
		}
		operation.Description = string.Join("\n\n", description.Distinct());

		operation.Responses ??= new();
		operation.Responses.TryAdd("401", new OpenApiResponse { Description = "Missing, invalid, expired or revoked credentials. Sign in again or supply a valid regional JWT." });
		if (authorization.Any(rule => !string.IsNullOrEmpty(rule.Roles) || !string.IsNullOrEmpty(rule.Policy)))
		{
			operation.Responses.TryAdd("403", new OpenApiResponse { Description = "Authenticated, but a required role or policy was not satisfied." });
		}
		return Task.CompletedTask;
	}
}
