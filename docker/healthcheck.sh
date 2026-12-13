#!/bin/bash
# Docker HEALTHCHECK for the QueryTree image (see Dockerfile). The runtime image has no curl or
# wget, so this sends the request with bash's /dev/tcp. Healthy when the anonymous settings
# endpoint answers 200, i.e. the app has started and its database migrations have run.
#
# The port is the one the app listens on: the first ASPNETCORE_URLS entry when that is set
# (it overrides ASPNETCORE_HTTP_PORTS), else the first ASPNETCORE_HTTP_PORTS entry (8080 in the
# .NET images). Customization:BaseUri needn't be added: the app also answers without the prefix.
set -u
url="${ASPNETCORE_URLS:-}"
url="${url%%;*}"
if [ -n "$url" ]; then
    port="${url##*:}"
    port="${port%%/*}"
else
    port="${ASPNETCORE_HTTP_PORTS:-8080}"
    port="${port%%[,;]*}"
fi

exec 3<>"/dev/tcp/127.0.0.1/${port}" || exit 1
printf 'GET /api/v1/settings HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' >&3
read -r -t 5 _ status _ <&3 || exit 1
[ "$status" = 200 ]
