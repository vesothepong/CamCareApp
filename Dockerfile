# Build stage: restores packages and publishes the API.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props .editorconfig ./
COPY src/ ./src/
RUN dotnet publish src/CamCare.Api/CamCare.Api.csproj -c Release -o /app /p:UseAppHost=false

# Run stage: the smaller runtime image, started as a non-root user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
# The folder for the authenticator encryption keys must be writable by the non-root user.
RUN mkdir /keys && chown $APP_UID:$APP_UID /keys
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "CamCare.Api.dll"]
