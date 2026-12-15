FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
RUN mkdir -p /data && chown $APP_UID /data
USER $APP_UID
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS tools
RUN dotnet tool install dotnet-ef --version 10.0.15 --tool-path /tools

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS src
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["src/Product.API/Product.API.csproj", "Product.API/"]
COPY ["src/Shared/Shared.csproj", "Shared/"]
RUN dotnet restore "Product.API/Product.API.csproj"
COPY ["src/Shared/", "Shared/"]
COPY ["src/Product.API/", "Product.API/"]
WORKDIR "/src/Product.API"

FROM src AS bundle
COPY --from=tools /tools /tools
RUN /tools/dotnet-ef migrations bundle --configuration $BUILD_CONFIGURATION --output /app/efbundle

FROM src AS publish
RUN dotnet publish "./Product.API.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS migrator
COPY --from=bundle /app/efbundle .
ENTRYPOINT ["./efbundle"]

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Product.API.dll"]
