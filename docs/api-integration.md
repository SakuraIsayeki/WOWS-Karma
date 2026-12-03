# Getting started

This reference serves the **{{REGION}} regional API**. Try a public operation with **Test Request**, or choose a credential for operations that need an account.

<!-- The live reference replaces the region and cookie placeholders with the server's configuration. -->

- **Browser session.** [Sign in with Wargaming and return to these docs](/api/auth/login?redirectUri=%2Fscalar). The browser sends the regional session cookie automatically.
- **Bearer JWT.** Under **Authentication**, open **Select Auth Type** and choose `jwt_auth`. Paste the JWT into **Token** without the `Bearer ` prefix.

Open [**HEAD /api/Auth**](#tag/auth/HEAD/api/Auth), choose **Test Request**, then **Send**. A **200** confirms the credential works in this region.

## Get a JWT for your integration

1. Follow the sign-in link using a Wargaming account in this region. The browser handles the interactive provider page and returns to `/api/auth/wg-callback`. The callback verifies the assertion and sets the **`{{COOKIE_NAME}}`** session cookie.
2. Open [**GET /api/Auth/refresh-token**](#tag/auth/GET/api/Auth/refresh-token) and send a test request with your browser session. Copy the returned JWT into Scalar's bearer field or your application's secret store.

Wargaming uses **OpenID 2.0**, not OpenID Connect or OAuth 2.0. There is no discovery URL, authorization-code exchange, client-credentials grant, password grant, API key, or Basic authentication for this API. A Wargaming application ID or Wargaming access token is not a WOWS Karma JWT. The callback is provider-facing; do not construct OpenID assertions yourself.

## Bearer tokens

Send `Authorization: Bearer <JWT>` on protected requests over HTTPS. An explicit Authorization header takes priority over the session cookie. Clear the **Token** field in Scalar to resume using your browser session after an invalid bearer token.

Set `API_BASE` to the regional API origin, without a trailing slash, and `WOWS_KARMA_JWT` to your JWT. These examples use a POSIX shell and curl:

```sh
curl --head "$API_BASE/api/auth" \
  --header "Authorization: Bearer $WOWS_KARMA_JWT"

curl "$API_BASE/api/auth/refresh-token" \
  --header "Authorization: Bearer $WOWS_KARMA_JWT"
```

The refresh response is the JWT string (normally `text/plain`; JSON content negotiation may quote it). It is not an object containing an `access_token` field. Refresh requires a currently valid token or cookie. Newly issued JWTs expire after eight days; refresh before expiry. After expiry or revocation, sign in again. Tokens are regional: the issuer, audience, signing key and user seed must match this API.

## Session cookies

The cookie name is configured per region (`Api:<REGION>:CookieName`). This reference uses **`{{COOKIE_NAME}}`**. The sign-in cookie lasts seven days and carries the Secure flag when issued over HTTPS. Signing in requires the deployment's callback URL and cookie domain to match its public hosts. Use HTTPS for deployed integrations.

For browser calls on this API origin, cookies are automatic. For a trusted web app on another origin, use `fetch(url, { credentials: 'include' })` and ensure browser cookie policy permits it; SameSite and third-party cookie restrictions can still block a cross-site session. Bearer auth is generally easier for external integrations. Browser JavaScript cannot set a `Cookie` request header: Scalar's cookie input cannot create a browser session. Sign in normally instead, or use a bearer token. A non-browser client may send the cookie directly or use a private curl cookie jar:

```sh
curl --head "$API_BASE/api/auth" \
  --cookie "{{COOKIE_NAME}}=$WOWS_KARMA_JWT"

curl "$API_BASE/api/auth/refresh-token" --cookie ./private-cookies.txt
```

Header and cookie authentication are **alternatives**, not two credentials required together. Keep credentials out of URLs, source control, screenshots and shared code samples. The reference does not enable persistent authentication storage or prefill tokens.

## Refresh, revoke and sign out

`GET /api/auth/refresh-token` returns a new JWT using current server-side roles and the existing account seed. It leaves the old JWT valid and does not update the browser cookie. To renew a browser session cookie, sign in again.

`POST /api/auth/renew-seed` changes the account seed and revokes **all previously issued tokens**, including cookies and refreshed JWTs. Its successful response is 200; subsequent requests with those credentials return 401. Only call this when you intend to sign out every existing session:

```sh
curl --request POST "$API_BASE/api/auth/renew-seed" \
  --header "Authorization: Bearer $WOWS_KARMA_JWT"
```

To sign out locally, clear Scalar's bearer field and remove the regional cookie via your browser or the site's sign-out controls. There is no API logout endpoint. Clearing a local credential does not revoke copies held elsewhere.

## SignalR authentication

The `/api/hubs/auth`, `/api/hubs/post` and `/api/hubs/notifications` endpoints are SignalR hubs, not REST operations in this document. The notifications hub requires authentication; the auth and post hubs allow anonymous connections. Individual hub operations may impose further rules.

Use the SignalR client's `accessTokenFactory` (JavaScript) or `AccessTokenProvider` (.NET) to return a current JWT. These clients send a bearer header where available; browser WebSocket and Server-Sent Events transports use the `access_token` query parameter. That query transport is accepted **only under `/api/hubs`**, never for ordinary REST endpoints. It is the same JWT validation and seed revocation as REST. Precedence is **Authorization header, hub query token, session cookie**. Protect hub URLs from logging and use HTTPS/WSS.

```js
const connection = new signalR.HubConnectionBuilder()
  .withUrl(`${apiBase}/api/hubs/notifications`, {
    accessTokenFactory: () => currentJwt
  })
  .withAutomaticReconnect()
  .build();
await connection.start();
```

The example assumes the Microsoft SignalR JavaScript client is loaded as `signalR`. Refresh `currentJwt` before expiry; reconnect or stop clients after revocation. An open connection is not a fresh HTTP authentication check on every message.

## Permissions and troubleshooting

| Result | Meaning and next step |
| --- | --- |
| 200 from HEAD /api/auth | The selected credential is valid on this regional API. |
| 401 | Missing, malformed, expired, wrong-region or revoked JWT. Clear stale explicit credentials and sign in again. Query tokens do not authenticate REST calls. |
| 403 | A valid account lacks a required role or policy, or Wargaming rejected a callback. Check the operation's permissions. |
| Login succeeds but Test Request gets 401 | Check API region, cookie domain, HTTPS and browser cookie settings; clear a stale bearer value. |
| Browser login fetch fails or shows CORS errors | Navigate to the sign-in link in the browser; redirects to the provider are interactive, rather than an API-client request. |

The staff roles are `admin` (administrator) and `mod` (community manager). A role list means one of those roles; separate authorization rules all apply. `admin` does not implicitly include `mod`. `RequireNoPlatformBans` rejects accounts with a posting ban or an active platform ban. Ownership rules and cooldowns can also restrict an operation after authentication. Refresh loads current roles; existing tokens retain their issued role claims until expiry or seed revocation.

The reference and OpenAPI JSON are public. Test requests execute real operations: use a development API and disposable accounts when exploring writes.

## Download the API contract

Use **Download OpenAPI Document** to generate a client from this region's contract. The OpenAPI 3.0 JSON lives at `/openapi/v1.json`. The versioned `/swagger/{version}/swagger.json` URL serves the same document. Older `/swagger` UI links redirect to `/scalar`.
