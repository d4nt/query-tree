# 1) React SPA (Web/Client) -> static files
FROM node:24-alpine AS client
WORKDIR /client
COPY Web/Client/package.json Web/Client/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY Web/Client/ ./
RUN npm run build

# 2) ASP.NET Core app, with the SPA build in wwwroot/
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS builder
WORKDIR /build
COPY . .
COPY --from=client /client/dist/ ./Web/wwwroot/
RUN dotnet restore
RUN dotnet publish --no-restore -c Release ./Web/QueryTree.csproj -o /dist

# 3) Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=builder /dist .
COPY --from=builder /build/Web/EmailTemplates ./EmailTemplates
VOLUME /var/lib/querytree
ENV ConnectionStrings__DefaultConnection="Filename=/var/lib/querytree/querytree.db;"
ENV Passwords__Keyfile="/var/lib/querytree/querytree.key"
CMD ["dotnet", "QueryTree.dll"]
