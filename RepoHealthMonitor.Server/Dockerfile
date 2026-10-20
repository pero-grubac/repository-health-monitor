# The API image. Build context is this folder (RepoHealthMonitor.Server), so the web app is never sent to Docker.
#   docker build -t repohealth-api .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# The project file alone first, so the package restore layer is reused until a package changes.
COPY RepoHealthMonitor.Api/RepoHealthMonitor.Api.csproj RepoHealthMonitor.Api/
RUN dotnet restore RepoHealthMonitor.Api/RepoHealthMonitor.Api.csproj

COPY RepoHealthMonitor.Api/ RepoHealthMonitor.Api/
RUN dotnet publish RepoHealthMonitor.Api/RepoHealthMonitor.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

# Chiseled: only the .NET runtime and what it needs. No shell, no package manager, and it runs as a non-root user,
# so a compromised process has very little to work with.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS final
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "RepoHealthMonitor.Api.dll"]
