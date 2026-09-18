FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

ENV HTTP_PROXY=http://host.docker.internal:7890
ENV HTTPS_PROXY=http://host.docker.internal:7890
ENV http_proxy=http://host.docker.internal:7890
ENV https_proxy=http://host.docker.internal:7890

COPY . .
RUN dotnet restore "Backend.fsproj"
RUN dotnet publish "Backend.fsproj" -c Release -o /app/publish /p:UseAppHost=false --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

RUN apt-get update \
	&& apt-get install -y --no-install-recommends libgssapi-krb5-2 \
	&& rm -rf /var/lib/apt/lists/*

ENV ASPNETCORE_URLS=http://+:80
EXPOSE 80

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "Backend.dll"]