FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/DatosApi/DatosApi.csproj src/DatosApi/
RUN dotnet restore src/DatosApi/DatosApi.csproj
COPY src/ src/
RUN dotnet publish src/DatosApi/DatosApi.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "DatosApi.dll"]
