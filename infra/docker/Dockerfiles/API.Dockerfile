FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
USER app
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Directory.Packages.props", "./"]
COPY ["Musically.API/Musically.API.csproj", "Musically.API/"]
RUN dotnet restore "./Musically.API/Musically.API.csproj"
COPY ["Musically.API/", "Musically.API/"]
WORKDIR "/src/Musically.API"
RUN dotnet publish "./Musically.API.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
ENV DOTNET_gcServer=0 \
    DOTNET_GCConserveMemory=9
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Musically.API.dll"]
