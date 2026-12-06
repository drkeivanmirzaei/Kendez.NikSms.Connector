# Stage 1: Build offline React SPA into src/NikSms.Connector.Host/wwwroot
FROM node:22-alpine AS web-build
WORKDIR /src/src/NikSms.Connector.Web
COPY src/NikSms.Connector.Web/package.json src/NikSms.Connector.Web/package-lock.json ./
RUN npm ci
COPY src/NikSms.Connector.Web/ ./
RUN npm run build

# Stage 2: Restore & publish .NET Host with embedded SPA
FROM mcr.microsoft.com/dotnet/sdk:9.0-alpine AS dotnet-build
WORKDIR /src
COPY Kendez.NikSms.Connector.sln ./
COPY src/NikSms.Connector.Core/NikSms.Connector.Core.csproj src/NikSms.Connector.Core/
COPY src/NikSms.Connector.Data/NikSms.Connector.Data.csproj src/NikSms.Connector.Data/
COPY src/NikSms.Connector.NikSmsClient/NikSms.Connector.NikSmsClient.csproj src/NikSms.Connector.NikSmsClient/
COPY src/NikSms.Connector.Host/NikSms.Connector.Host.csproj src/NikSms.Connector.Host/
RUN dotnet restore src/NikSms.Connector.Host/NikSms.Connector.Host.csproj

COPY src/ src/
COPY --from=web-build /src/src/NikSms.Connector.Host/wwwroot ./src/NikSms.Connector.Host/wwwroot
RUN dotnet publish src/NikSms.Connector.Host/NikSms.Connector.Host.csproj \
    -c Release \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false \
    /p:DebugType=none

# Stage 3: Rootless minimal runtime image
FROM mcr.microsoft.com/dotnet/aspnet:9.0-alpine AS final
RUN apk add --no-cache icu-libs tzdata \
    && addgroup -g 10001 -S niksms \
    && adduser -u 10001 -S -G niksms -H -s /sbin/nologin niksms \
    && mkdir -p /data \
    && chown -R 10001:10001 /data

WORKDIR /app
COPY --from=dotnet-build /app/publish ./

ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    NIKSMS_CONNECTOR_DATA_DIR=/data \
    ASPNETCORE_URLS=http://+:5080

VOLUME ["/data"]
EXPOSE 5080

USER 10001:10001

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD wget -qO- http://127.0.0.1:5080/healthz >/dev/null || exit 1

ENTRYPOINT ["dotnet", "niksms-connector.dll"]
