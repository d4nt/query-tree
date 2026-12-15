# QueryTree image. See docs/docker.md for running it (volume, settings, keyfile, reverse proxy).

# 1) React SPA (Web/Client) -> static files
FROM --platform=$BUILDPLATFORM node:26-alpine AS client
WORKDIR /client
COPY Web/Client/package.json Web/Client/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY Web/Client/ ./
RUN npm run build

# Both build stages run on the builder's own platform (--platform=$BUILDPLATFORM): the publish is
# framework-dependent, so its output is portable and a multi-arch build needs no emulation here.

# 2) ASP.NET Core app, with the SPA build in wwwroot/.
# The SDK and runtime tags follow the app's TargetFramework (net10.0 in Web/QueryTree.csproj): a
# 10.0 app doesn't start on the 11.0 runtime image, so move the three together (see
# .github/dependabot.yml, which leaves major .NET image updates to a person).
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS builder
WORKDIR /build
COPY . .
COPY --from=client /client/dist/ ./Web/wwwroot/
RUN dotnet restore ./Web/QueryTree.csproj
RUN dotnet publish --no-restore -c Release ./Web/QueryTree.csproj -o /dist

# 3) Runtime. The publish output includes EmailTemplates/ at the app root (/app/EmailTemplates).
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=builder /dist .

# QueryTree's own data (SQLite database with the Hangfire jobs, querytree.key, and the ASP.NET Core
# data protection keys that protect sign-in cookies and reset links) lives in /var/lib/querytree.
# The app runs as the image's non-root `app` user (uid/gid 1654, $APP_UID), which owns that folder;
# a new named volume mounted there takes the ownership from the image. The app creates the
# dataprotection-keys folder in it on first start (owner-only, mode 700).
RUN mkdir -p /var/lib/querytree \
    && chown "$APP_UID:$APP_UID" /var/lib/querytree \
    && chmod 0700 /var/lib/querytree
VOLUME /var/lib/querytree
ENV ConnectionStrings__DefaultConnection="Filename=/var/lib/querytree/querytree.db;" \
    Passwords__Keyfile="/var/lib/querytree/querytree.key" \
    DataProtection__KeysFolder="/var/lib/querytree/dataprotection-keys"
USER $APP_UID

# The app listens on ASPNETCORE_HTTP_PORTS (8080 by default in the .NET images). The health check
# asks the anonymous settings endpoint (docker/healthcheck.sh; the image has no curl or wget).
EXPOSE 8080
COPY --chmod=0755 docker/healthcheck.sh /usr/local/bin/querytree-healthcheck
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD ["/usr/local/bin/querytree-healthcheck"]

CMD ["dotnet", "QueryTree.dll"]
