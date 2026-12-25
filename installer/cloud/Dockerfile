# Image de l'installeur : le serveur est déjà compilé (voir tools/Build-CloudInstaller.ps1).
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY app/ .
ENV CUBANE_CLOUD_DATA=/data
EXPOSE 8765
USER $APP_UID
ENTRYPOINT ["dotnet", "Cubane.Cloud.dll"]
