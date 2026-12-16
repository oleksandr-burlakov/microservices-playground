FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS tools
RUN dotnet tool install dotnet-ef --version 10.0.15 --tool-path /tools

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS src
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["src/Payment.Worker/Payment.Worker.csproj", "Payment.Worker/"]
COPY ["src/Shared/Shared.csproj", "Shared/"]
RUN dotnet restore "Payment.Worker/Payment.Worker.csproj"
COPY ["src/Shared/", "Shared/"]
COPY ["src/Payment.Worker/", "Payment.Worker/"]
WORKDIR "/src/Payment.Worker"

FROM src AS bundle
COPY --from=tools /tools /tools
RUN /tools/dotnet-ef migrations bundle --configuration $BUILD_CONFIGURATION --output /app/efbundle

FROM src AS publish
RUN dotnet publish "./Payment.Worker.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS migrator
COPY --from=bundle /app/efbundle .
ENTRYPOINT ["./efbundle"]

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Payment.Worker.dll"]
