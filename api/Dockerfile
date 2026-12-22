FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1
COPY .editorconfig Directory.Build.props Directory.Packages.props global.json ./
COPY src/Host/ClinicIntake.Host.csproj src/Host/packages.lock.json src/Host/
COPY src/Modules/Access/ClinicIntake.Modules.Access.csproj src/Modules/Access/packages.lock.json src/Modules/Access/
RUN dotnet restore src/Host --locked-mode
COPY src/ src/
RUN dotnet publish src/Host --no-restore -c Release -o /app -p:UseAppHost=false

# No shell, no package manager, and a user that is not root.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "ClinicIntake.Host.dll"]
