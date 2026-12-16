FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
ARG VERSION=0.1.0
WORKDIR /source

COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/McpSqlServer.Server/McpSqlServer.Server.csproj src/McpSqlServer.Server/
RUN dotnet restore src/McpSqlServer.Server/McpSqlServer.Server.csproj -a $TARGETARCH

COPY src/ src/
RUN dotnet publish src/McpSqlServer.Server/McpSqlServer.Server.csproj -c Release -a $TARGETARCH --no-restore -p:Version=$VERSION -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "McpSqlServer.Server.dll"]
