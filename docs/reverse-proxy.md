# Behind a reverse proxy

A Kapwa instance on the internet sits behind a reverse proxy, such as nginx, Traefik or Caddy, that ends https and talks to Kapwa over plain http. The proxy passes the browser's scheme and address in the `X-Forwarded-Proto` and `X-Forwarded-For` headers. Kapwa takes them only from a proxy it has been told to trust, so tell it which one.

| Setting | Environment variable | Default | What it is |
|---|---|---|---|
| `ReverseProxy:TrustedProxies` | `ReverseProxy__TrustedProxies` | only loopback, inside Kapwa's own container or host | The addresses or ranges of the proxies Kapwa takes forwarded headers from, separated by commas or spaces, such as `172.30.0.0/16, 10.0.0.5`. |

Each entry is an IP address or a range such as `172.30.0.0/16`. Kapwa refuses to start when an entry is anything else, such as a host name, and the error names the entry and the setting. Setting it replaces the default: loopback is then trusted only when it is listed. A proxy seen at an IPv4 address written in IPv6 form (`::ffff:172.30.0.1`) is matched by its IPv4 form.

`compose.yaml` sets it to `172.30.0.0/16`, the subnet it gives its own network, which fits a proxy on the Docker host (see "Keeping Kapwa's port to the proxy").

## Why Kapwa must trust the proxy

Without it, Kapwa ignores the forwarded headers and sees every request as plain http from the proxy's address:

- The session cookie is not marked `Secure`.
- Kapwa sends no `Strict-Transport-Security`, since it sends that header only over https.
- The visitor rate limit counts every visitor as one client, the proxy, so one visitor can use up the limit for all (see "Rate limits").
- Web sign-in sends the identity provider a callback URL that starts with `http://`, which the provider refuses.

Kapwa takes only `X-Forwarded-For` and `X-Forwarded-Proto`, and takes one address from `X-Forwarded-For`, so it expects one proxy in front of it. It never reads `X-Forwarded-Host`.

## Finding the value

When a request comes through a proxy that Kapwa does not trust, Kapwa logs a warning, once for each address:

```
A request came through a proxy at 172.30.0.1 that Kapwa does not trust, so Kapwa ignored its X-Forwarded headers. If that is your reverse proxy, add 172.30.0.1 to ReverseProxy:TrustedProxies.
```

The address is the one Kapwa sees the proxy at. For a proxy in a container, `docker network inspect <network>` lists its address. For a proxy on the Docker host, Kapwa sees the network's gateway, which the same command shows.

An address can change when a container or a network is recreated, so trust the network's range, not one address, and give the network a fixed subnet, as below.

In Docker, the default never covers a proxy. Without `ReverseProxy:TrustedProxies`, Kapwa trusts only loopback, which in a container is the container itself: a proxy on the same host reaches Kapwa from the network's gateway, not from loopback. Outside Docker, a proxy on the same host as Kapwa is on loopback and needs no setting.

## Keeping Kapwa's port to the proxy

A sender that reaches Kapwa directly from a trusted address can claim any client address and scheme. Kapwa's port must be open to the proxy and nobody else, in one of two ways. Either one gives the network a fixed subnet, and `ReverseProxy:TrustedProxies` names that subnet. Pick a range that nothing else on the host uses, and keep the two equal when changing it.

For a proxy on the Docker host, publish the port on loopback only, as `compose.yaml` does. The proxy reaches Kapwa at `127.0.0.1:8080`, and Kapwa sees it from the compose network's gateway, which is inside the subnet:

```yaml
services:
  app:
    ports: ["127.0.0.1:8080:8080"]
    environment:
      ReverseProxy__TrustedProxies: 172.30.0.0/16

networks:
  default:
    ipam:
      config:
        - subnet: 172.30.0.0/16
```

For a proxy in a container, drop `ports` and put Kapwa and the proxy on a network they share. Nothing outside Docker can then reach Kapwa, and the proxy reaches it at `http://app:8080`:

```yaml
services:
  app:
    networks:
      - default
      - proxy
    environment:
      ReverseProxy__TrustedProxies: 172.31.0.0/16

networks:
  proxy:
    name: kapwa-proxy
    ipam:
      config:
        - subnet: 172.31.0.0/16
```

Give the proxy's own compose file the same network as `external: true`, named `kapwa-proxy`.

## What the proxy must do

- Pass the browser's `Host` header unchanged. Kapwa ignores `X-Forwarded-Host` and builds the callback URL it sends the identity provider from the Host it receives, so a proxy that replaces Host breaks web sign-in. The address `create_citation_image_upload` or `create_source_file_upload` gives an agent for sending a file is built from the same Host, so it too points at the wrong place when the proxy replaces it.
- Set `X-Forwarded-For` to the client's address, and `X-Forwarded-Proto` to `https`.
- Pass WebSockets for `/api/hubs/live`, the connection an open tab keeps to Kapwa. Without them it falls back to slower transports.
- Allow a request body larger than `Media:MaxHoldingFileBytes` (environment variable `Media__MaxHoldingFileBytes`), 4294967296 bytes (4 GiB) by default. An upload onto a source sends the file as the request's body, and so does an agent's upload of a source file to `/api/media-uploads/`, so a proxy with a smaller limit refuses larger files before they reach Kapwa. Raise the proxy's limit together with the setting.

The proxy need not send `Strict-Transport-Security` or frame protection: Kapwa sends them itself. Outside the Development environment, every response to an https request, including one a trusted proxy forwarded as https, carries `Strict-Transport-Security: max-age=2592000` (30 days), except for the hosts `localhost`, `127.0.0.1` and `[::1]`. Every response carries `X-Frame-Options: DENY`, and every response that sets no `Content-Security-Policy` of its own carries `Content-Security-Policy: frame-ancestors 'none'`, so no other site can frame Kapwa's pages. A proxy that adds its own `Strict-Transport-Security` sends the header twice, so set it in one place.

Kapwa compresses the web app's own files (its scripts, stylesheets, SVG images and pages) with Brotli or gzip, whichever the browser accepts, so the proxy need not compress them. It deliberately leaves the answers of `/api` and `/mcp` uncompressed: the size of a compressed https answer can help an attacker guess a secret in it (the BREACH attack). A proxy should not compress `/api` or `/mcp` either, so if yours compresses responses, turn that off for both.

## nginx

nginx replaces `Host` with the name of the upstream unless told otherwise, and its default `client_max_body_size` is 1 MB, so an upload fails with a 413 until it is raised. It also passes WebSockets only when it forwards the `Upgrade` and `Connection` headers. This configuration, where `map` goes at `http` level beside the server block, covers all three:

```nginx
map $http_upgrade $connection_upgrade {
    default upgrade;
    ''      close;
}

server {
    listen 443 ssl;
    server_name kapwa.example.com;

    ssl_certificate     /etc/ssl/kapwa.example.com/fullchain.pem;
    ssl_certificate_key /etc/ssl/kapwa.example.com/privkey.pem;

    location / {
        proxy_pass http://127.0.0.1:8080;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection $connection_upgrade;
        client_max_body_size 4200m;
    }
}
```

Change `proxy_pass` to `http://app:8080` for a proxy that shares a network with Kapwa.

## Traefik

Traefik passes the client's `Host` header to the service unless `passHostHeader` is set to false, so leave it at its default, and it sets `X-Forwarded-For` and `X-Forwarded-Proto` itself and passes WebSockets. Traefik's buffering middleware can limit the size of a request body: its `maxRequestBodyBytes` is unlimited by default, so if you use it, do not set it below the upload limit.

## Caddy

Caddy passes the incoming `Host` header to the backend unchanged and sets `X-Forwarded-For` and `X-Forwarded-Proto` itself, and it passes WebSockets:

```
kapwa.example.com {
    reverse_proxy 127.0.0.1:8080
}
```

Caddy's documentation for `reverse_proxy` states no limit on the size of a request body. Make sure that nothing in your configuration sets one below the upload limit.

## Maps

While an admin has maps on (README.md, "System"), a visitor's browser asks the hosts named in the map style for the style, the tiles, the fonts and the icons. None of it passes through Kapwa. MapLibre's own code comes from Kapwa's address with the rest of the web app, its worker and its stylesheet under `/maplibre`.

### Content-Security-Policy

Kapwa's own `Content-Security-Policy` holds only `frame-ancestors`, so maps work as they are. A proxy that sets a stricter policy must let them through, on every response, since a worker goes by the policy its own script came with:

- `worker-src 'self'`, for MapLibre's worker. It needs no `blob:`.
- `connect-src 'self'` and every host the style names, such as `https://tiles.openfreemap.org`: the style, tiles, fonts, icons and PMTiles archives are all fetched.
- `img-src 'self' data:`, for the buttons on the map.

These are only what maps add. The rest of the web app needs its own, such as `connect-src` for the live hub's WebSocket.

### Referrer-Policy

The map asks for its style, tiles, fonts and icons without a `Referer` header. A PMTiles archive is asked for under the browser's own rule, which sends another host the address of the site and not of the page. Kapwa sets no `Referrer-Policy`. A proxy may add `Referrer-Policy: same-origin`, which keeps `Referer` from every other host. The host of a map still learns the site's address either way, from the `Origin` header the browser sends with each of these requests.

### Serving a map of your own

To have no other host learn who looks at what, serve the style and all it names yourself: a [PMTiles](https://docs.protomaps.com/pmtiles/) archive of the area you need, and the fonts (glyphs) and icons (sprite) of the style. Give the style's address under Admin › System, not the archive's, and name the archive inside the style as a source:

```json
"sources": { "map": { "type": "vector", "url": "pmtiles://https://kapwa.example.com/maps/region.pmtiles" } }
```

Write the addresses inside the style in full, and over https when Kapwa is on https, or the browser refuses them. Kapwa writes the numbers on its pins in the font `Noto Sans Regular`, so include it among the fonts.

The browser reads an archive a piece at a time, so whatever serves it must:

- answer a request with a `Range` header with `206` and those bytes alone. A server that sends the whole file instead leaves the map empty.
- leave it uncompressed, with no gzip or Brotli on the way, since the ranges count the bytes of the file as it is. The tiles inside are compressed already.

On Kapwa's own address, a folder the proxy serves is enough. In nginx, which answers ranges of files by itself, put this beside the `location /` above:

```nginx
location /maps/ {
    alias /srv/maps/;
    gzip off;
}
```

The light style URL is then a path, such as `/maps/light.json`. On another host, the style, the archive, the fonts and the icons must each come with CORS headers for Kapwa's address:

```
Access-Control-Allow-Origin: https://kapwa.example.com
Access-Control-Allow-Headers: Range
Access-Control-Expose-Headers: ETag
```

The last lets the browser notice that an archive was replaced while a page was open.

## Rate limits

Kapwa limits the requests under `/api` and `/mcp`, in fixed windows of one minute:

| Setting | Environment variable | Default | What it counts |
|---|---|---|---|
| `RateLimiting:User:PermitLimit` | `RateLimiting__User__PermitLimit` | 1000 | The requests of one signed-in user, by web session or MCP token together. One user's count never refuses another user. |
| `RateLimiting:Visitor:PermitLimit` | `RateLimiting__Visitor__PermitLimit` | 300 | The requests with no signed-in user, per client address: the web app's own requests before sign-in, visitors reading the tree while public access is on, everyone signed in with a shared password, and requests with a missing or invalid session or token, which still count when Kapwa refuses them. |

Each must be a whole number of at least 1, and Kapwa refuses to start otherwise, naming the setting; one left blank counts as not set. The client address is the one a trusted proxy forwards, which is why the proxy must be trusted: otherwise every visitor shares the proxy's count. Visitors behind one shared address, such as an office's, share a count too, so raise the visitor limit if they reach it.

A refused request answers 429 with a `Retry-After` header giving the seconds until the window ends and the body `{"code": "rate_limited", "message": "Too many requests. Wait a moment and try again."}`. `/health`, `/alive`, `/robots.txt`, the web app's files and pages, `/signin-oidc` and `/.well-known/oauth-protected-resource` are never limited.

Signing in with a shared password (README.md, "Access") has a limit of its own, which no setting changes: a client address gets 10 wrong passwords in any 15 minutes. Over IPv6 the addresses of one /64 network count as one here, since one connection usually has a whole /64 and could otherwise change address to keep guessing. After the 10th, every further attempt from it, one with the right password included, answers 429 until the earliest of the 10 is 15 minutes old, with a `Retry-After` header giving the seconds until then and a body such as `{"code": "too_many_attempts", "message": "Too many wrong passwords. Try again in 12 minutes."}`. Right passwords do not count, and an attempt refused this way does not lengthen the wait. The count is kept in memory, so a restart clears it. This limit too rests on trusting the proxy: otherwise everyone shares one count, and one person's wrong passwords lock everyone out.

## Crawlers and bots

Kapwa asks every search engine and crawler to stay out, and no setting changes it, whether public access is on or off:

- Every response to a request for an allowed host carries `X-Robots-Tag: noindex, nofollow`, which keeps pages out of search results. The 400 Kapwa gives a request for any other host (see "AllowedHosts") does not carry it.
- `GET /robots.txt` answers without a session with `User-agent: *` and `Disallow: /`, which asks every crawler to fetch nothing. It is the signal AI training crawlers honour.

The proxy must pass the header through and must pass `/robots.txt` through to Kapwa, not serve a `robots.txt` of its own in front of it.

Both are requests. Search engines and well-behaved crawlers follow them; a scraper ignores them. Kapwa blocks no bot, and the visitor rate limit (see "Rate limits") slows a scraper without stopping one. So while public access is on, treat whatever the public can read as published, and set how living people show to the public with that in mind (README.md, "Access"). A copy that a search engine or an archive took before a setting was tightened stays with them.

To refuse named crawlers, do it at the proxy, by `User-Agent`. The names below are examples: replace them with the crawlers you want to refuse.

In nginx, put this at `server` level, beside the `location /` above:

```nginx
if ($http_user_agent ~* "(GPTBot|CCBot)") { return 403; }
```

`~*` matches without regard to case.

In Caddy, put these lines in the site block, beside `reverse_proxy`; `respond` is ordered before it whichever comes first:

```
@bots header_regexp User-Agent (?i)(GPTBot|CCBot)
respond @bots 403
```

Caddy's patterns are Go's RE2 syntax, where the `(?i)` flag makes the match case-insensitive.

Traefik has no built-in middleware that refuses a request by user agent. A router rule using `HeaderRegexp` on `User-Agent` can instead send the matching requests to another service, such as one that answers 403.

## AllowedHosts

`AllowedHosts` (environment variable `AllowedHosts`) lists the host names Kapwa answers to, separated by semicolons, such as `kapwa.example.com`, and `*.example.com` matches every subdomain. It is optional and defaults to `*`, any host. Behind a proxy that routes by Host it adds little, since the proxy sends Kapwa only the requests for Kapwa's own name. It is worth setting when anything other than such a proxy can reach Kapwa's port.

Kapwa answers a request for any other host with 400 before anything else, `/health` and `/alive` included. A health probe must then send an allowed Host. Traefik's health check, for one, sends the address of the server it checks, such as the container's name, unless its `hostname` option is set.

## The framework's variable

`ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` still works, but it makes Kapwa trust forwarded headers from any sender, and Kapwa logs a warning at startup to say so. Set `ReverseProxy:TrustedProxies` instead, and remove the variable. When both are set, only the proxies `ReverseProxy:TrustedProxies` lists are trusted.

## Signing in through Authentik

Web sign-in and MCP access each need a provider in Authentik, and the two must agree so that one person is one Kapwa user. README.md's "Web sign-in" and "MCP tools" sections say what each setting does.

For web sign-in, create an OAuth2/OpenID provider with the client type confidential and an application for it, here with the slug `kapwa`:

- Redirect URI: `https://<kapwa>/signin-oidc`, where `<kapwa>` is the host the browser reaches Kapwa at, with strict matching.
- `Oidc__Authority`: the provider's issuer, copied exactly from its discovery document (`https://<authentik>/application/o/kapwa/.well-known/openid-configuration`), trailing slash included: `https://<authentik>/application/o/kapwa/`.
- `Oidc__ClientId` and `Oidc__ClientSecret`: the provider's client ID and client secret.

For MCP clients, create a second provider with the client type public, which uses PKCE and has no secret, and an application for it, here with the slug `kapwa-mcp`:

- Redirect URIs: those of the MCP clients you use, with strict matching. For claude.ai and Claude Desktop they are `https://claude.ai/api/mcp/auth_callback` and `https://claude.com/api/mcp/auth_callback`.
- `McpAuth__Authority`: the provider's issuer, `https://<authentik>/application/o/kapwa-mcp/`, exactly, trailing slash included. Kapwa publishes it to MCP clients, which compare it with the issuer Authentik gives.
- `McpAuth__Audience`: the provider's client ID, which Authentik puts in the tokens' `aud`.

Both providers need:

- A signing key, such as the authentik Self-signed Certificate, so their tokens are signed RS256. Without one, Authentik signs them HS256 with the client secret, which Kapwa does not accept.
- The same subject mode, so that a person's web sign-in and their MCP tokens carry the same `sub` and open the same Kapwa user. The default, based on the user's hashed ID, does for both.
- The `openid` and `profile` scope mappings. The default `profile` mapping sends the user's Authentik group names in a `groups` claim, which Kapwa reads by default. It also sends the user's name, which Kapwa keeps to suggest who they are in the tree. With "Include claims in id_token" left on, as it is by default, the groups reach Kapwa at web sign-in and in MCP tokens. Set `Oidc__AdminGroup`, `Oidc__EditorGroup`, `Oidc__ViewerGroup` and `Oidc__GuestGroup` to the Authentik group names exactly, such as `kapwa-admins`.

The connectors of claude.ai and Claude Desktop run on Anthropic's servers, which fetch Kapwa's `/.well-known/oauth-protected-resource` and Authentik's discovery document and exchange tokens at Authentik's token endpoint from `160.79.104.0/21`. Both Kapwa and Authentik must answer that range: no IP or country block, challenge page or sign-in gate in front of either may stop it. Claude Code connects from your own machine instead.
