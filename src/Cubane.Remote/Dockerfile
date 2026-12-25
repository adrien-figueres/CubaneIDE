FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/Cubane.Core/ src/Cubane.Core/
COPY src/Cubane.Remote/ src/Cubane.Remote/
RUN dotnet publish src/Cubane.Remote/Cubane.Remote.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV Remote__Container=true
ENV Remote__Port=8765
EXPOSE 8765
USER $APP_UID
ENTRYPOINT ["dotnet", "Cubane.Remote.dll"]
