# Build the image with build-image.sh, which sets every argument from
# settings.env and global.json.
ARG SDK_IMAGE
ARG NODE_IMAGE
ARG BASE_IMAGE

# The .NET SDK with the programs that the unit tests use.
FROM --platform=$BUILDPLATFORM ${SDK_IMAGE} AS test-tools
COPY docker/multifile/install-test-tools.sh /usr/local/bin/
RUN install-test-tools.sh && rm -rf /var/lib/apt/lists/*

# We compile on the processor of the build machine for linux-musl-x64, so that
# nothing slow runs under emulation.
FROM --platform=$BUILDPLATFORM ${SDK_IMAGE} AS backend
ARG FRAMEWORK
WORKDIR /src
COPY . .
RUN --mount=type=cache,target=/root/.nuget/packages \
    . docker/multifile/settings.env \
 && export "$BUILD_VERSION_VARIABLE=$OFFICIAL_VERSION" "$BUILD_BRANCH_VARIABLE=multifile" \
 && ./build.sh --backend -r linux-musl-x64 -f "$FRAMEWORK" \
 && mkdir -p _output/UI \
 && ./build.sh --packages -r linux-musl-x64 -f "$FRAMEWORK" \
 && mv "_artifacts/linux-musl-x64/$FRAMEWORK/$APP_NAME" /bin-folder \
 && rm -rf "/bin-folder/$APP_NAME.Update" /bin-folder/UI
# Files from NuGet packages, such as ffprobe, can be executable only for root, but
# the application runs as another user.
RUN chmod -R a+rX /bin-folder

FROM --platform=$BUILDPLATFORM ${NODE_IMAGE} AS frontend
WORKDIR /src
COPY . .
RUN ./build.sh --frontend

# The sqlite3 program with its libraries, in a folder of its own. Installing
# the package in the final image could replace the library that the
# application uses.
FROM --platform=linux/amd64 ${BASE_IMAGE} AS sqlite
RUN apk add --no-cache sqlite \
 && mkdir /sqlite \
 && cp /usr/bin/sqlite3 /lib/ld-musl-x86_64.so.1 /sqlite/ \
 && ldd /usr/bin/sqlite3 | sed -n 's|.* => \(/usr/lib/[^ ]*\) .*|\1|p' | xargs -I '{}' cp '{}' /sqlite/ \
 && printf '#!/bin/sh\nexec /opt/sqlite/ld-musl-x86_64.so.1 --library-path /opt/sqlite /opt/sqlite/sqlite3 "$@"\n' > /sqlite/run \
 && chmod 755 /sqlite/run

FROM --platform=linux/amd64 ${BASE_IMAGE} AS image
ARG APP
ARG PACKAGE_VERSION
RUN rm -rf "/app/$APP/bin" \
 && sed -i \
      -e "s|^PackageVersion=.*|PackageVersion=$PACKAGE_VERSION-multifile|" \
      -e "s|^PackageAuthor=.*|PackageAuthor=modified multifile build, not an official release|" \
      "/app/$APP/package_info" \
 && printf '\nModified multifile build: %s\n' "$PACKAGE_VERSION" >> /build_version
COPY --from=backend /bin-folder/ /app/${APP}/bin/
COPY --from=frontend /src/_output/UI/ /app/${APP}/bin/UI/
COPY --from=sqlite /sqlite/ /opt/sqlite/
COPY docker/multifile/settings.env /etc/multifile/settings.env
COPY --chmod=755 docker/multifile/start.sh /usr/local/bin/multifile-start
RUN ln -s /opt/sqlite/run /usr/local/bin/sqlite3
ENTRYPOINT ["/usr/local/bin/multifile-start"]
