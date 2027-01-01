FROM node:22-alpine@sha256:0e1754758c2df4cfa3e68d59e2e1b7374bb7fd9ea6328eaaacf15cc934af8202 AS frontend-build
WORKDIR /web

COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci

COPY frontend/index.html frontend/tsconfig.json ./
COPY frontend/src/ src/
COPY frontend/public/ public/
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:11.0.101@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/BuildingBlocks/Anonymizer.BuildingBlocks/Anonymizer.BuildingBlocks.csproj src/BuildingBlocks/Anonymizer.BuildingBlocks/
COPY src/BuildingBlocks/Anonymizer.BuildingBlocks.AspNetCore/Anonymizer.BuildingBlocks.AspNetCore.csproj src/BuildingBlocks/Anonymizer.BuildingBlocks.AspNetCore/
COPY src/Infrastructure/Anonymizer.Infrastructure/Anonymizer.Infrastructure.csproj src/Infrastructure/Anonymizer.Infrastructure/
COPY src/Modules/Anonymization/Anonymization/Anonymizer.Anonymization.csproj src/Modules/Anonymization/Anonymization/
COPY src/Modules/Identity/Contracts/Anonymizer.Identity.Contracts.csproj src/Modules/Identity/Contracts/
COPY src/Modules/Identity/Identity/Anonymizer.Identity.csproj src/Modules/Identity/Identity/
COPY src/Modules/Notifications/Notifications/Anonymizer.Notifications.csproj src/Modules/Notifications/Notifications/
COPY src/Hosts/Anonymizer.Web.Api/Anonymizer.Web.Api.csproj src/Hosts/Anonymizer.Web.Api/

RUN dotnet restore src/Hosts/Anonymizer.Web.Api/Anonymizer.Web.Api.csproj

COPY src/ src/
RUN dotnet publish src/Hosts/Anonymizer.Web.Api/Anonymizer.Web.Api.csproj \
    -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1@sha256:7307feb1b08419ff3d001b9f0280fbc090f5ec31f8de3caddac5b460e9e284a9 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
COPY --from=frontend-build /web/dist/ ./wwwroot/
RUN mkdir -p /var/lib/anonymizer/keys /var/lib/anonymizer/artifacts \
    && chown "$APP_UID" /var/lib/anonymizer/keys /var/lib/anonymizer/artifacts \
    && chmod 700 /var/lib/anonymizer/keys /var/lib/anonymizer/artifacts
USER $APP_UID
ENTRYPOINT ["dotnet", "Anonymizer.Web.Api.dll"]
