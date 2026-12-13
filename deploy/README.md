# Deploy

The real environment files are untracked and live outside the repository. `deploy/labradio.env.example`
lists every key; make one real copy per host (both-hosts group plus that host's group).
Names `deploy/labradio.env` and `deploy/.env` are ignored by git.

## 1. Dashboard (workstation)

```text
docker run --rm -d --name aspire-dashboard -p 18888:18888 -p 18889:18889 \
  -e DASHBOARD__OTLP__AUTHMODE=ApiKey -e DASHBOARD__OTLP__PRIMARYAPIKEY=<key> \
  mcr.microsoft.com/dotnet/aspire-dashboard:13.6.5
```

OTLP/gRPC listens on container port 18889. Hosts send the header `x-otlp-api-key=<key>`
(`OTEL_EXPORTER_OTLP_HEADERS`). The dashboard is a developer tool.

## 2. Assets (workstation only)

```text
dotnet run tools/fetch-assets.cs -- --manifest deploy/assets.json --dest <asset-root>
```

## 3. Publish

```text
dotnet publish src/LabRadio.Speech.Host -r linux-arm64 -c Release --self-contained -p:PublishSingleFile=false -o <publish-root>/speech
dotnet publish src/LabRadio.Director.Host -r linux-arm64 -c Release --self-contained -p:PublishSingleFile=false -o <publish-root>/director
```

## 4. Deploy (board)

1. Once: `loginctl enable-linger <session-user>`.
2. `systemctl --user stop labradio-director labradio-speech` (director first).
3. `rsync --delete` `<publish-root>/speech`, `<publish-root>/director` and `<asset-root>` (with `--exclude cache/`) to `<install-root>`.
4. Copy `deploy/systemd/*.service` to the user unit folder (`%h/.config/systemd/user/`); set
   `<install-root>` and `<env-file>`.
5. `systemctl --user daemon-reload`.
6. `systemctl --user start labradio-speech labradio-director` (speech first).

## 5. Board checks

Quickstart §6, checks 1 to 5: exit check, ident, sink check, publish check, asset check.
Risk: `pw-play` may fall back to another sink when the speaker is absent; then the sink is
named in the player call (plan.md Risks).
