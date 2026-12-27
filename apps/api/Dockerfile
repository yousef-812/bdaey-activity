# ---- build ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Bdaey.Api.csproj .
RUN dotnet restore

COPY . .
RUN dotnet publish -c Release -o /app/publish /p:UseAppHost=false

# ---- runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

# The catalog's image bytes. The directory is created and handed to the app user here, so a
# named volume mounted over it inherits an owner that can write. Without the volume the files
# live inside the container, and the next deploy takes every product image with it.
RUN mkdir -p /var/lib/bdaey/storage && chown -R app:app /var/lib/bdaey/storage
ENV Storage__Root=/var/lib/bdaey/storage

USER app
ENTRYPOINT ["dotnet", "Bdaey.Api.dll"]
