FROM node:24-alpine AS web
WORKDIR /web
COPY src/Kapwa.Web/package.json src/Kapwa.Web/package-lock.json ./
RUN npm ci
COPY src/Kapwa.Web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Kapwa.Core/Kapwa.Core.csproj src/Kapwa.Core/
COPY src/Kapwa.Api/Kapwa.Api.csproj src/Kapwa.Api/
COPY src/Kapwa.ServiceDefaults/Kapwa.ServiceDefaults.csproj src/Kapwa.ServiceDefaults/
RUN dotnet restore src/Kapwa.Api/Kapwa.Api.csproj

COPY src/ src/
RUN dotnet publish src/Kapwa.Api/Kapwa.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
COPY --from=web /web/dist/kapwa-web/browser ./wwwroot
RUN mkdir -p /data/media /data/cache && chown -R $APP_UID /data
USER $APP_UID
ENV ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
EXPOSE 8080
ENTRYPOINT ["dotnet", "Kapwa.Api.dll"]
