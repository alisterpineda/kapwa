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
RUN mkdir -p /data/media && chown $APP_UID /data/media
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Kapwa.Api.dll"]
