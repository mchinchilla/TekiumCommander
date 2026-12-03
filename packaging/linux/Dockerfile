# Packs the Linux AppImage (docs/adr/0031). The app is published on the host; this only runs vpk, which needs the
# .NET 10 runtime it targets and mksquashfs, which macOS lacks. VPK_VERSION comes from dotnet-tools.json.
FROM mcr.microsoft.com/dotnet/sdk:10.0
ARG VPK_VERSION
RUN apt-get update \
 && apt-get install -y --no-install-recommends squashfs-tools zstd \
 && rm -rf /var/lib/apt/lists/* \
 && dotnet tool install --tool-path /opt/vpk vpk --version "$VPK_VERSION"
ENV PATH="/opt/vpk:$PATH"
