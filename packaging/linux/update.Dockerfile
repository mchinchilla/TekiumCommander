# The update test (docs/adr/0032): the verify image plus what drives a window and photographs the screen.
FROM tekium-linux-verify
RUN apt-get update \
 && apt-get install -y --no-install-recommends xdotool x11-apps imagemagick procps \
 && rm -rf /var/lib/apt/lists/*
