FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY TAIH_Almacen.Api/TAIH_Almacen.Api.csproj TAIH_Almacen.Api/
COPY TAIH_Almacen.Api.Domain/TAIH_Almacen.Api.Domain.csproj TAIH_Almacen.Api.Domain/
COPY TAIH_Almacen.Api.Presenters/TAIH_Almacen.Api.Presenters.csproj TAIH_Almacen.Api.Presenters/
COPY TAIH_Almacen.Api.Infraestructura/TAIH_Almacen.Api.Infraestructura.csproj TAIH_Almacen.Api.Infraestructura/
COPY TAIH_Almacen.Web/TAIH_Almacen.Web.csproj TAIH_Almacen.Web/
RUN dotnet restore TAIH_Almacen.Api/TAIH_Almacen.Api.csproj
COPY TAIH_Almacen.Api/ TAIH_Almacen.Api/
COPY TAIH_Almacen.Api.Domain/ TAIH_Almacen.Api.Domain/
COPY TAIH_Almacen.Api.Presenters/ TAIH_Almacen.Api.Presenters/
COPY TAIH_Almacen.Api.Infraestructura/ TAIH_Almacen.Api.Infraestructura/
COPY TAIH_Almacen.Web/ TAIH_Almacen.Web/
RUN dotnet publish TAIH_Almacen.Api/TAIH_Almacen.Api.csproj -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "TAIH_Almacen.Api.dll"]
