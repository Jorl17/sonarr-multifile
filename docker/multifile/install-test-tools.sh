#!/bin/bash
# Install the programs that the unit tests use. Run in the .NET SDK image.
#
# For an older Debian release, files are missing on the update server, and
# later the whole release is only in the archive. We use the first package
# source from which the installation works.
set -u
. /etc/os-release

install_tools() {
    apt-get update && apt-get install -y --no-install-recommends libsqlite3-0 sqlite3 mediainfo ffmpeg
}

install_tools && exit 0
[ "$ID" = debian ] || exit 1
for server in deb.debian.org archive.debian.org; do
    echo "The installation did not work. We try again with $server."
    echo "deb http://$server/debian $VERSION_CODENAME main" > /etc/apt/sources.list
    install_tools && exit 0
done
exit 1
