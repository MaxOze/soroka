FROM golang:1.26-bookworm AS go
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
COPY --from=go /usr/local/go /usr/local/go
ENV PATH="/usr/local/go/bin:${PATH}" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_GENERATE_ASPNET_CERTIFICATE=false \
    CGO_ENABLED=0 GOMAXPROCS=4 GOMODCACHE=/src/.build/tdl-check/modules
WORKDIR /src
COPY global.json NuGet.Config ./
COPY Tools/tdl-looplet/go.* Tools/tdl-looplet/
RUN go -C Tools/tdl-looplet mod download
COPY Tools/tdl-looplet/ Tools/tdl-looplet/
RUN go -C Tools/tdl-looplet test -mod=readonly -count=1 ./...
COPY Core/ Core/
COPY Tests/*.cs Tests/*.csproj Tests/
RUN dotnet publish Tests/Tests.csproj -c Release -r linux-x64 --self-contained true -o /checks
COPY Desktop/ Desktop/
RUN dotnet publish Desktop/Looplet.csproj -c Release -r linux-x64 --self-contained true -o /app \
    && test -x /app/tdl-looplet && test -x /app/Looplet

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-noble AS smoke
RUN apt-get update && apt-get install -y --no-install-recommends \
    libsqlite3-0 util-linux bsdutils libfontconfig1 fonts-dejavu-core libx11-6 libxext6 \
    libxrender1 libxrandr2 libxi6 libxcursor1 libxfixes3 libxinerama1 libice6 libsm6 \
    libgl1 libglib2.0-0t64 libdbus-1-3 xvfb xauth xdotool \
    && test -x /usr/bin/script && rm -rf /var/lib/apt/lists/*
COPY --from=build /app/ /app/
COPY --from=build /checks/ /checks/
COPY Tests/linux-smoke.sh /checks/
RUN sed -i 's/\r$//' /checks/linux-smoke.sh
USER app
WORKDIR /tmp
ENV LANG=C.UTF-8
ENTRYPOINT ["timeout","420","xvfb-run","-a","-s","-screen 0 1440x900x24","bash","/checks/linux-smoke.sh"]
