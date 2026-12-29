# The CLSR room service. Build it from a bundle made by make_bundle.py: the bundle's own folder is the whole context.
#   python3 -B backend/rooms/deploy/make_bundle.py        (from the project root)
#   docker build -t clsr-rooms Builds/CLSR-Rooms-YYYYMMDD-HHMMSS
# Every COPY is relative to the bundle. Nothing outside it is needed, and .dockerignore names what may enter.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Clsr.Rooms.csproj packages.lock.json ./
COPY shared/ shared/
RUN dotnet restore --locked-mode
COPY *.cs ./
COPY Rooms/ Rooms/
COPY Storage/ Storage/
COPY Support/ Support/
COPY Research/ Research/
COPY Http/ Http/
RUN dotnet publish --no-restore -c Release -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./
# Rooms belong on a persistent disk mounted at /data. Without CLSR_ROOM_STORE the service keeps them in memory only.
RUN mkdir /data && chown 10001 /data && chmod 700 /data
ENV DOTNET_EnableDiagnostics=0 DOTNET_CLI_TELEMETRY_OPTOUT=1 PORT=10000
USER 10001
EXPOSE 10000
ENTRYPOINT ["dotnet", "clsr-rooms.dll"]
