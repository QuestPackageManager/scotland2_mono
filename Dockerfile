# check=skip=FromPlatformFlagConstDisallowed

# Builds the Linux and Windows packages without installing any tools:
#
#   docker build --target test .                # runs the tests
#   docker build --output artifacts .           # writes the packages to artifacts/
#
# BSIPA is not included, because it only builds against an installed copy of Beat Saber. Nor are the macOS
# packages, which need a Mac.

# x64 like the games, also on ARM computers.
FROM --platform=linux/amd64 mcr.microsoft.com/dotnet/sdk:10.0-noble AS tools
ARG QPM_VERSION=2.0.0
ARG QPM_SHA256=d9a1250e9b1cd82d11a93a7871500abf82e14f0584d77d341e0955d39238f559
RUN apt-get update \
    && apt-get install -y --no-install-recommends gcc gcc-mingw-w64-x86-64 libc6-dev meson mono-devel ninja-build unzip \
    && rm -rf /var/lib/apt/lists/*
RUN curl -fsSL -o /tmp/qpm2.zip \
        "https://github.com/QuestPackageManager/QPM.CLI/releases/download/v${QPM_VERSION}/qpm2-linux-x64.zip" \
    && echo "${QPM_SHA256}  /tmp/qpm2.zip" | sha256sum -c - \
    && unzip -q /tmp/qpm2.zip -d /usr/local/bin \
    && chmod +x /usr/local/bin/qpm2 \
    && rm /tmp/qpm2.zip
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src

FROM tools AS source
COPY . .

FROM source AS test
RUN --mount=type=cache,target=/root/.nuget/packages dotnet run build.cs test

FROM source AS build
RUN --mount=type=cache,target=/root/.nuget/packages dotnet run build.cs package win-x64 linux-x64

# Only the packages, for --output.
FROM scratch AS package
COPY --from=build /src/artifacts/*.zip /
