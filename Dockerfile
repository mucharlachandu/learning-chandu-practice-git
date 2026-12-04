# syntax=docker/dockerfile:1
# Multi-stage build: React SPA + ASP.NET Core API in one image, served from one origin (ADR-005).

FROM node:22-alpine AS web
WORKDIR /web
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# global.json is intentionally not copied: the SDK image provides a current 10.0 SDK.
COPY Directory.Build.props Directory.Packages.props DigitalBank.slnx ./
COPY src/DigitalBank.Domain/DigitalBank.Domain.csproj src/DigitalBank.Domain/
COPY src/DigitalBank.Application/DigitalBank.Application.csproj src/DigitalBank.Application/
COPY src/DigitalBank.Infrastructure/DigitalBank.Infrastructure.csproj src/DigitalBank.Infrastructure/
COPY src/DigitalBank.Api/DigitalBank.Api.csproj src/DigitalBank.Api/
RUN dotnet restore src/DigitalBank.Api/DigitalBank.Api.csproj
COPY src/ src/
RUN dotnet publish src/DigitalBank.Api/DigitalBank.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    Email__PickupDirectory=/tmp/mail
COPY --from=build /app ./
COPY --from=web /web/dist ./wwwroot
# Non-root user provided by the official .NET images.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "DigitalBank.Api.dll"]
