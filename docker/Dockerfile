# Build stage. The whole source tree is copied so one Dockerfile can build any
# of the standalone servers; the project to publish and the assembly to run are
# supplied as build arguments.
#
# It runs on the builder's own architecture whatever the image is for. The
# output is architecture-neutral assemblies, so one native publish serves every
# platform; compiling for arm64 under emulation instead takes over five minutes
# where the native compile takes twenty seconds.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build

ARG PROJECT
ARG ASSEMBLY

WORKDIR /source

COPY Directory.Build.props ./
COPY src/ src/

RUN dotnet restore "$PROJECT"

# No apphost: it would be a native executable for the builder's architecture, and
# the entrypoint starts the assembly through `dotnet` anyway.
RUN dotnet publish "$PROJECT" \
    --configuration Release \
    --no-restore \
    -p:UseAppHost=false \
    --output /app

# Migration bundle stage. The schema is applied by a migration bundle instead of
# by the servers, so the bundle is built here and no server image ever carries
# the ability to change the schema. It needs the SDK, the tool manifest and the
# Entity Framework tools, none of which reach a runtime image.
#
# Native to the builder like the stage above, but the bundle is an executable,
# so it is cross-compiled for the platform the image is for.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS bundle

WORKDIR /source

COPY Directory.Build.props ./
COPY .config/ .config/
COPY src/ src/

RUN dotnet restore src/Shared/Mgo2Server.Shared.csproj

RUN dotnet tool restore

# Declared here and not above, so the platforms share every step before this one.
ARG TARGETARCH

# Docker calls the architecture amd64 where .NET calls it x64; arm64 is arm64 to
# both.
RUN dotnet ef migrations bundle \
    --project src/Shared/Mgo2Server.Shared.csproj \
    --configuration Release \
    --target-runtime "linux-$(echo "$TARGETARCH" | sed 's/^amd64$/x64/')" \
    --output /bundle/efbundle

# Migration stage. The database is the stock postgres image and carries nothing
# of ours; this image is the only thing that changes its schema. It runs the
# bundle once per deployment and exits: the Argo PreSync Job on the cluster, and
# the `migrate` service of the compose files, which the servers wait for with the
# service_completed_successfully condition.
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS migrate

RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /bundle
COPY --from=bundle /bundle/efbundle ./

# The connection reaches the bundle from the environment rather than from the
# artifact, so a published bundle carries no credential. Both variable names are
# accepted, in the order the servers resolve them.
ENTRYPOINT ["sh", "-c", "exec ./efbundle --connection \"${DATABASE_CONNECTION_STRING:-$DATABASE_URL}\""]

# Runtime stage. This is the last stage, so a build that names no target gets a
# server image.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

# libgssapi-krb5-2 is for Npgsql, which probes GSSAPI when a connection asks for
# Kerberos-integrated security; without the native library the runtime prints
# "Error: libgssapi_krb5.so.2: cannot open shared object file" on the first
# database connection. tini is the container's init, and the entrypoint below
# explains why that is not optional.
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 tini \
    && rm -rf /var/lib/apt/lists/*

ARG ASSEMBLY
ENV MGO2_SERVER_ASSEMBLY=$ASSEMBLY

# The ASP.NET base image sets ASPNETCORE_HTTP_PORTS=8080, which the host turns
# into a server URL. Kestrel then overrides that URL with the endpoint the HTTP
# API configures from HTTP_PORT and logs "Overriding address(es) 'http://*:8080'"
# on every start. Clearing the inherited value leaves the app in sole control of
# the binding; the other roles are console apps and never read it.
ENV ASPNETCORE_HTTP_PORTS=

WORKDIR /app
COPY --from=build /app ./

# The HTTP API mirrors the launcher files into its Static directory, so that
# cache has to be writable by the non-root user the k3s deployment runs the
# container as. Only the HTTP image carries a Static directory; the other roles
# have none.
RUN [ -d /app/Static ] && chown -R 1000:1000 /app/Static || true

# The servers read their configuration from appsettings.json. The committed
# example has the deployment defaults; a deployment mounts its own
# appsettings.json over this one, and a runtime environment variable of the same
# name overrides any file value, so secrets never have to be baked into an image.
COPY appsettings.example.json ./appsettings.json

# tini is the container's first process, so that no server is. The init of a PID
# namespace carries SIGNAL_UNKILLABLE, and the kernel discards any signal whose
# disposition is the default for it — the SIGABRT the runtime raises against
# itself when a server dies of an unhandled exception, included. So a server
# that dies of one does not die: the runtime calls abort, the signal is
# swallowed, and its fallback spins on the main thread for as long as the
# container lives. Nothing restarts the pod, because the container never exits,
# and nothing stops it either: the shutdown signal reaches a process whose only
# live thread is already inside that fallback, so the pod sits in Terminating
# for the whole of its grace period with a core pinned. `kubectl delete --force`
# does not clear it; a cgroup kill, which is what `crictl stop` performs, does.
# On a node with four cores and fifteen servers, a database that is away once
# costs most of the node until each one is removed by hand (the runtime's own
# report of the first half is dotnet/runtime#118049). Under an init the server is
# an ordinary process: the fatal signal ends it, the platform restarts the
# container, and tini forwards SIGTERM to it, so a rollout's graceful drain is
# unchanged.
#
# exec is still right here: it makes the server tini's own child rather than the
# shell's, so the signal tini forwards is the server's to handle.
ENTRYPOINT ["/usr/bin/tini", "--", "sh", "-c", "exec dotnet \"$MGO2_SERVER_ASSEMBLY\".dll"]
