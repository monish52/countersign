# Build from the folder that holds countersign, relay and coldpass: docker build -f coldpass/Dockerfile .
FROM node:24-slim AS web
WORKDIR /coldpass/web
COPY coldpass/web/package*.json ./
RUN npm ci --no-fund --no-audit
COPY coldpass/web ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
COPY countersign /countersign
COPY coldpass /coldpass
COPY --from=web /coldpass/src/Coldpass/wwwroot /coldpass/src/Coldpass/wwwroot
RUN dotnet publish /coldpass/src/Coldpass -c Release -r linux-x64 --self-contained false -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
ENV PORT=8080 TZ=Asia/Kolkata Database=/tmp/coldpass/coldpass.db ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
USER app
EXPOSE 8080
CMD ["sh", "-c", "exec dotnet Coldpass.dll --urls http://0.0.0.0:$PORT"]
