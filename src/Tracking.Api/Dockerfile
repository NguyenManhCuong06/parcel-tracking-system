FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["src/Shared/Shared.csproj", "src/Shared/"]
COPY ["src/Tracking.Api/Tracking.Api.csproj", "src/Tracking.Api/"]
RUN dotnet restore "src/Tracking.Api/Tracking.Api.csproj"

COPY . .
RUN dotnet build "src/Tracking.Api/Tracking.Api.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "src/Tracking.Api/Tracking.Api.csproj" -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Tracking.Api.dll"]