# Upstream Block Page for Technitium DNS Server

A [Technitium DNS Server](https://technitium.com/dns/) app that shows your block page when an upstream resolver such as Quad9 blocks a domain, instead of a browser DNS error.

## Why

If Technitium forwards to a filtering resolver such as [Quad9](https://quad9.net), that resolver can block domains your own block lists don't know about. Quad9 answers those with `NXDOMAIN`, so the user gets "this site can't be reached" and no explanation.

Technitium already recognises these blocks and labels them as upstream blocked in the dashboard and query logs. The client still receives `NXDOMAIN`, though, so the Block Page app never gets a chance to show its page.

This app rewrites those answers so the browser lands on your block page, the same as for a domain on your own lists.

## How it works

The app is a DNS post processor. It runs on each response just before Technitium sends it to the client.

Quad9 marks a block as `NXDOMAIN` with an **empty authority section**. A genuine `NXDOMAIN` includes the zone's SOA record. When the app sees that pattern on a recursive answer, it replaces it:

| Query type | Answer sent |
|---|---|
| `A` | Your block page IPv4 address |
| `AAAA` | Your block page IPv6 address, or an empty answer if you haven't set one |
| Anything else | An empty `NOERROR`, so the client goes on to ask for `A` |

It leaves these alone:

- Domains blocked by Technitium's own block lists, which already get the block page.
- Answers from your own zones.
- Genuine `NXDOMAIN` answers that include an SOA record.
- Queries from DNSSEC-aware clients (the `DO` bit is set), because a rewritten answer would fail their validation.

## Requirements

- Technitium DNS Server 15.x (tested on 15.6.2 in Docker).
- The built-in **Block Page** app, installed and serving a page.
- An upstream that signals blocks this way. Quad9's filtered service (`9.9.9.9`) does.
- Docker, to build. You don't need the .NET SDK installed locally.

## Download

Get `UpstreamBlockPage.zip` from the [latest release](https://github.com/EnricoVentola/technitium-upstream-block-page/releases/latest), then follow [Install](#install). The release notes say which Technitium version it was built against.

If the release doesn't work with your Technitium version, build it yourself as shown next.

## Build

Only needed if you don't use a release.

The app compiles against the DLLs inside your running Technitium container, so it always matches your server version.

```bash
git clone https://github.com/EnricoVentola/technitium-upstream-block-page.git
cd technitium-upstream-block-page
bash build.sh       # or bash build.sh <container-name> if yours isn't called "dns"
```

This produces `UpstreamBlockPage.zip`.

## Install

1. In the Technitium web console, open **Apps** and choose **Install**.
2. Name it `Upstream Block Page`, select `UpstreamBlockPage.zip` (from a release or your own build) and install it.
3. Open the app's **Config** and add the IP your block page is served on:

```json
{
  "enabled": true,
  "blockPageAddresses": ["192.0.2.10"],
  "ttl": 30
}
```

To find that IP, query a domain that's on one of your own block lists. The Block Page app answers with the IP it serves the page on:

```bash
dig @<your-dns-server> <a-blocked-domain> +short
```

### Settings

| Setting | Default | Meaning |
|---|---|---|
| `enabled` | `true` | Turns the app on or off. |
| `blockPageAddresses` | `[]` | IPv4 and/or IPv6 addresses of the block page. The app does nothing until you set at least one. |
| `ttl` | `30` | TTL in seconds of the rewritten answer. Keep it short, so a domain Quad9 unblocks starts working again quickly. |

## Test

Quad9 keeps `isitblocked.org` blocked as a test domain:

```bash
dig @<your-dns-server> isitblocked.org +short
```

This should return your block page IP. Without the app you'd get `NXDOMAIN`.

## Showing the reason on the block page

Technitium passes the upstream block to the Block Page app as an Extended DNS Error, so your page's `{BLOCKING-INFO}` text includes something like:

```
BlockedByUpstreamDnsServer: isitblocked.org was blocked by dns.quad9.net:853 (9.9.9.9)
```

A custom `index.html` can look for `quad9` or `BlockedByUpstream` in that text to show a dedicated message.

## DNS Rebinding Protection

If you use the DNS Rebinding Protection app and your block page is on a private address (`10.x`, `172.16-31.x`, `192.168.x`), it would normally strip the address from this app's answer. To avoid that, the app marks its answer as authoritative, which rebinding protection allows through. You don't need to change your rebinding protection settings.

## Limitations

- **HTTPS sites show a certificate warning first.** The block page can't present a trusted certificate for someone else's domain. Sites on the HSTS preload list may refuse to load at all.
- **Some false positives are possible.** A broken domain whose name servers return `NXDOMAIN` without an SOA record would also get the block page instead of an error. This is rare.
- **DNSSEC-aware clients still get `NXDOMAIN`**, as described above.
- **Rewritten answers carry the authoritative (AA) flag**, so they aren't stripped by DNS Rebinding Protection. Ordinary clients ignore this flag.
- The app relies on the Quad9 signal. Other filtering resolvers that use a different signal, such as `0.0.0.0` answers, aren't handled.

## Uninstall

Open **Apps** in the web console and uninstall **Upstream Block Page**. Upstream blocks go back to being plain `NXDOMAIN` answers.

## Licence

MIT. See [LICENSE](LICENSE).

This is an independent project and isn't affiliated with Technitium or Quad9.
