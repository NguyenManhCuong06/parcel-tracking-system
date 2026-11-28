FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["src/Shared/Shared.csproj", "src/Shared/"]
COPY ["src/Notification.Service/Notification.Service.csproj", "src/Notification.Service/"]
RUN dotnet restore "src/Notification.Service/Notification.Service.csproj"

COPY . .
RUN dotnet build "src/Notification.Service/Notification.Service.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "src/Notification.Service/Notification.Service.csproj" -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Notification.Service.dll"]