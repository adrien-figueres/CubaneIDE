# Image de l'installeur : le serveur est déjà compilé (voir tools/Build-RemoteInstaller.ps1).
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY app/ .
ENV CUBANE_REMOTE_DATA=/data
EXPOSE 8765
USER $APP_UID
ENTRYPOINT ["dotnet", "Cubane.Remote.dll"]
