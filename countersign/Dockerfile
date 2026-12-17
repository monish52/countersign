# Build from the folder that holds countersign, relay and coldpass: docker build -f countersign/Dockerfile .
FROM node:24-slim AS web
WORKDIR /countersign/web
COPY countersign/web/package*.json ./
RUN npm ci --no-fund --no-audit
COPY countersign/web ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
COPY countersign /countersign
COPY --from=web /countersign/src/Countersign.Server/wwwroot /countersign/src/Countersign.Server/wwwroot
RUN dotnet publish /countersign/src/Countersign.Server -c Release -r linux-x64 --self-contained false -o /out/server \
 && dotnet publish /countersign/src/Countersign.Box -c Release -r linux-x64 --self-contained false -o /out/box

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app/server
COPY --from=build /out /app
COPY countersign/start.sh /app/start.sh
# TZ: people write the time on the lab's wall clock, and this lab is in India.
# This image is the public practice demo. Practice mode means known PINs and a reset button, so never use it for real records.
ENV Practice=true MostPictureMB=300
ENV PORT=8080 TZ=Asia/Kolkata BoxBesideServer=http://127.0.0.1:5201 KeyFolder=/tmp/box-keys DataFolder=/tmp/box
USER app
EXPOSE 8080
CMD ["sh", "/app/start.sh"]
