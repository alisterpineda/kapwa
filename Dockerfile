# Builds Kapwa's image: the API with the web app in its wwwroot. Both build stages run on the machine that
# builds, whatever platform the image is for, and the last stage runs no command, so an image for another
# architecture builds without emulation. CI passes the two arguments; a plain `docker build .` leaves them
# empty, and the image then reports the project file's version with no commit.
#   KAPWA_RELEASE_VERSION  a release's number, such as 0.1.0, from the tag it was built from
#   KAPWA_COMMIT           the full SHA of the commit, which .dockerignore keeps the build from reading itself

FROM --platform=$BUILDPLATFORM node:24-alpine AS web
WORKDIR /web
COPY src/Kapwa.Web/package.json src/Kapwa.Web/package-lock.json ./
RUN npm ci
COPY src/Kapwa.Web/ ./
RUN npm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /source

COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Kapwa.Core/Kapwa.Core.csproj src/Kapwa.Core/
COPY src/Kapwa.Api/Kapwa.Api.csproj src/Kapwa.Api/
COPY src/Kapwa.ServiceDefaults/Kapwa.ServiceDefaults.csproj src/Kapwa.ServiceDefaults/
RUN dotnet restore src/Kapwa.Api/Kapwa.Api.csproj -a $TARGETARCH

COPY src/ src/
ARG KAPWA_RELEASE_VERSION=
ARG KAPWA_COMMIT=
RUN dotnet publish src/Kapwa.Api/Kapwa.Api.csproj -c Release -o /app -a $TARGETARCH --no-restore \
    -p:KapwaReleaseVersion=$KAPWA_RELEASE_VERSION -p:SourceRevisionId=$KAPWA_COMMIT
# The data root, made here because the last stage runs no command.
RUN mkdir -p /data/media /data/cache

FROM mcr.microsoft.com/dotnet/aspnet:10.0
LABEL org.opencontainers.image.source=https://github.com/alisterpineda/kapwa
WORKDIR /app
COPY --from=build /app .
COPY --from=web /web/dist/kapwa-web/browser ./wwwroot
# A named volume mounted at /data/media starts as a copy of this folder, with its owner, so Kapwa can write to it.
COPY --from=build --chown=$APP_UID:$APP_UID /data /data
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Kapwa.Api.dll"]
