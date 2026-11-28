FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["src/Shared/Shared.csproj", "src/Shared/"]
COPY ["src/Customer.Client/Customer.Client.csproj", "src/Customer.Client/"]
RUN dotnet restore "src/Customer.Client/Customer.Client.csproj"

COPY . .
RUN dotnet build "src/Customer.Client/Customer.Client.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "src/Customer.Client/Customer.Client.csproj" -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Customer.Client.dll"]