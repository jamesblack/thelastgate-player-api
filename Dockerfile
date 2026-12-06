# Builds the service from the repo root. The Core submodule must be checked out: in Dokploy, turn on
# "Enable Submodules" for the application's Git source.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

COPY external/thelastgate-godot/Directory.Build.props external/thelastgate-godot/.editorconfig external/thelastgate-godot/
COPY external/thelastgate-godot/src/TheLastGate.Core/ external/thelastgate-godot/src/TheLastGate.Core/
RUN test -f external/thelastgate-godot/src/TheLastGate.Core/TheLastGate.Core.csproj \
    || { echo "The Core submodule is empty. Enable submodules for this build." >&2; exit 1; }

COPY Directory.Build.props .editorconfig ./
COPY src/SeenItems.Api/SeenItems.Api.csproj src/SeenItems.Api/
RUN dotnet restore src/SeenItems.Api/SeenItems.Api.csproj

COPY src/SeenItems.Api/ src/SeenItems.Api/
RUN dotnet publish src/SeenItems.Api/SeenItems.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "SeenItems.Api.dll"]
