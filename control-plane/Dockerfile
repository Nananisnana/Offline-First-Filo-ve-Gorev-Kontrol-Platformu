# --- derleme ---
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/ src/
RUN dotnet restore src/FleetControl.Host/FleetControl.Host.csproj
RUN dotnet publish src/FleetControl.Host/FleetControl.Host.csproj -c Release -o /app --no-restore

# --- çalışma ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# aspnet imajı varsayılan olarak 8080'i dinler (ASPNETCORE_HTTP_PORTS)
ENV DOTNET_gcServer=0
EXPOSE 8080
# İmajın hazır root olmayan kullanıcısı
USER $APP_UID
ENTRYPOINT ["dotnet", "FleetControl.Host.dll"]
