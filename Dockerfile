# Stage 1: Build React + TypeScript PWA
FROM node:22-alpine AS web-build
WORKDIR /src/web
COPY web/package.json web/package-lock.json* ./
RUN npm install --no-audit --no-fund
COPY web/ ./
RUN npm run build

# Stage 2: Publish ASP.NET Core 10 API
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build
WORKDIR /src
COPY src/DiscountReminder.Core/ src/DiscountReminder.Core/
COPY src/WishPal.Api/ src/WishPal.Api/
RUN dotnet publish src/WishPal.Api/WishPal.Api.csproj -c Release -o /app/publish

# Stage 3: Minimal runtime serving both API and PWA
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=api-build /app/publish ./
COPY --from=web-build /src/web/dist ./wwwroot
ENV WISHPAL_DATA_DIR=/data
ENV ASPNETCORE_URLS=http://0.0.0.0:5088
VOLUME ["/data"]
EXPOSE 5088
ENTRYPOINT ["sh", "-c", "export ASPNETCORE_URLS=http://0.0.0.0:${PORT:-5088}; exec dotnet WishPal.Api.dll"]
