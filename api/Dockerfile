FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1
COPY .editorconfig Directory.Build.props Directory.Packages.props global.json ./
COPY src/Host/ClinicIntake.Host.csproj src/Host/packages.lock.json src/Host/
COPY src/Modules/Access/ClinicIntake.Modules.Access.csproj src/Modules/Access/packages.lock.json src/Modules/Access/
COPY src/Modules/Audit/ClinicIntake.Modules.Audit.csproj src/Modules/Audit/packages.lock.json src/Modules/Audit/
COPY src/Modules/Forms/ClinicIntake.Modules.Forms.csproj src/Modules/Forms/packages.lock.json src/Modules/Forms/
COPY src/Modules/Intake/ClinicIntake.Modules.Intake.csproj src/Modules/Intake/packages.lock.json src/Modules/Intake/
COPY src/Modules/Integrations/ClinicIntake.Modules.Integrations.csproj src/Modules/Integrations/packages.lock.json src/Modules/Integrations/
COPY src/FormEngine/ClinicIntake.FormEngine.csproj src/FormEngine/packages.lock.json src/FormEngine/
RUN dotnet restore src/Host --locked-mode
COPY src/ src/
# The seeded forms and sections are outside this folder. compose.yaml names it as an extra context.
COPY --from=contracts forms/ /contracts/forms/
COPY --from=contracts sections/ /contracts/sections/
RUN dotnet publish src/Host --no-restore -c Release -o /app -p:UseAppHost=false

# The external services for the demo and for local work. It is no part of the API image.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build-simulator
WORKDIR /src
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1
COPY .editorconfig Directory.Build.props Directory.Packages.props global.json ./
COPY src/Simulator/ src/Simulator/
RUN dotnet restore src/Simulator --locked-mode
RUN dotnet publish src/Simulator --no-restore -c Release -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS simulator
WORKDIR /app
COPY --from=build-simulator /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "ClinicIntake.Simulator.dll"]

# No shell, no package manager, and a user that is not root.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "ClinicIntake.Host.dll"]
