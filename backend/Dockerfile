FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS base
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY ["Coeurva.Api.csproj", "."]
RUN dotnet restore "Coeurva.Api.csproj"
COPY . .
RUN dotnet publish "Coeurva.Api.csproj" -c Release -o /app/publish --no-restore

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .

# Disable appsettings.json hot-reload watchers: each one opens an inotify instance,
# and Render's containers cap inotify instances low enough (128) that a few restarts
# exhaust it and crash the app on startup before it can even bind to a port.
ENV DOTNET_hostBuilder__reloadConfigOnChange=false

ENTRYPOINT ["dotnet", "Coeurva.Api.dll"]
