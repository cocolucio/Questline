FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json ./
COPY src/Questline/Questline.csproj src/Questline/
RUN dotnet restore src/Questline/Questline.csproj
COPY src/Questline/ src/Questline/
RUN dotnet publish src/Questline/Questline.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# /app is not writable by the image's non-root user; the demo database is throwaway anyway.
# Render terminates TLS and its proxy addresses are unknown, so trust X-Forwarded-For/Proto from any source.
ENV ConnectionStrings__Questline="Data Source=/tmp/questline.db" \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
USER $APP_UID
# Render passes the port to listen on in PORT.
ENTRYPOINT ["sh", "-c", "ASPNETCORE_HTTP_PORTS=${PORT:-10000} exec dotnet Questline.dll"]
