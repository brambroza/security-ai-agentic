# ---------- 1) Action Console (React + MUI) ----------
FROM node:22-alpine AS web
WORKDIR /web
COPY web/console/package.json web/console/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/console/ ./
RUN npm run build -- --outDir /out/console --emptyOutDir

# ---------- 2) Action Service (.NET 8) ----------
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/ActionService/ActionService.csproj src/ActionService/
RUN dotnet restore src/ActionService/ActionService.csproj
COPY src/ActionService/ src/ActionService/
RUN dotnet publish src/ActionService/ActionService.csproj -c Release -o /app --no-restore

# ---------- 3) runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
# CA ภายใน (FortiGate / Wazuh / NetBox) วางไฟล์ .crt ไว้ที่ deploy/certs ก่อน build
COPY deploy/certs/ /usr/local/share/ca-certificates/
RUN update-ca-certificates
COPY --from=build /app ./
COPY --from=web /out/console ./wwwroot/console
ENV ASPNETCORE_URLS=http://0.0.0.0:8080 \
    TZ=Asia/Bangkok
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "ActionService.dll"]
