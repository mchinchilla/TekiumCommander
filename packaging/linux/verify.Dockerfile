# Runs the AppImage on a plain Debian with a virtual X server (docs/adr/0031): only what a desktop already has, plus
# ICU (no InvariantGlobalization, invariant 7). No .NET: the app is self-contained.
FROM debian:bookworm-slim
RUN apt-get update \
 && apt-get install -y --no-install-recommends xvfb xauth libx11-6 libice6 libsm6 libfontconfig1 libicu72 ca-certificates \
 && rm -rf /var/lib/apt/lists/*
