# Build from the folder that holds countersign, relay and coldpass: docker build -f relay/Dockerfile .
FROM node:24-slim AS web
WORKDIR /relay/web
COPY relay/web/package*.json ./
RUN npm ci --no-fund --no-audit
COPY relay/web ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
COPY countersign /countersign
COPY relay /relay
COPY --from=web /relay/src/Relay/wwwroot /relay/src/Relay/wwwroot
RUN dotnet publish /relay/src/Relay -c Release -r linux-x64 --self-contained false -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
# This image is the public practice demo. Practice mode means known PINs and a reset button, so never use it for real records.
ENV Practice=true
ENV PORT=8080 TZ=Asia/Kolkata Database=/tmp/relay/relay.db
USER app
EXPOSE 8080
CMD ["sh", "-c", "exec dotnet Relay.dll --urls http://0.0.0.0:$PORT"]
