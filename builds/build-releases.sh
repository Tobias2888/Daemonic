#!/usr/bin/env bash
#
# Builds release packages of Daemonic for amd64 and arm64:
#   - Debian/Ubuntu      .deb
#   - Arch Linux         .pkg.tar.zst
#   - Any distribution   .AppImage
#
# All packages are written to builds/release-assets/.
#
# Usage:
#   builds/build-releases.sh [version]
#
# Without an argument the script shows the last version (<Version> in
# src/Daemonic.App/Daemonic.App.csproj) and asks for the new one; pressing Enter keeps it.
# The chosen version is written back to the .csproj. release-assets/ is emptied before building.
# Set ARCHS to build only some architectures, e.g.  ARCHS="amd64" builds/build-releases.sh
#
# Requirements: dotnet SDK, dpkg-deb, makepkg + fakeroot, curl.
# appimagetool and the AppImage runtimes are downloaded into builds/.cache on first use.

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
PROJECT="$REPO_ROOT/src/Daemonic.App/Daemonic.App.csproj"
ASSETS_DIR="$SCRIPT_DIR/assets"
OUTPUT_DIR="$SCRIPT_DIR/release-assets"
CACHE_DIR="$SCRIPT_DIR/.cache"
WORK_DIR="$SCRIPT_DIR/.work"

APP_NAME="daemonic"
APP_EXECUTABLE="Daemonic.App"
INSTALL_DIR="/opt/daemonic"
MAINTAINER="Tobias2888"
HOMEPAGE="https://github.com/Tobias2888/Daemonic"
DESCRIPTION="GUI for starting, stopping and inspecting systemd services"

ARCHS="${ARCHS:-amd64 arm64}"

APPIMAGETOOL_URL="https://github.com/AppImage/appimagetool/releases/download/continuous"
RUNTIME_URL="https://github.com/AppImage/type2-runtime/releases/download/continuous"

# ----------------------------------------------------------------------------- helpers

log() {
    printf '\033[1;34m==>\033[0m %s\n' "$*"
}

die() {
    printf '\033[1;31mError:\033[0m %s\n' "$*" >&2
    exit 1
}

require() {
    local tool
    for tool in "$@"; do
        command -v "$tool" > /dev/null 2>&1 || die "'$tool' is required but not installed."
    done
}

# Maps our architecture names to the names each tool expects.
dotnet_rid() {
    case "$1" in
        amd64) echo "linux-x64" ;;
        arm64) echo "linux-arm64" ;;
        *) die "Unknown architecture '$1'" ;;
    esac
}

pacman_arch() {
    case "$1" in
        amd64) echo "x86_64" ;;
        arm64) echo "aarch64" ;;
    esac
}

appimage_arch() {
    pacman_arch "$1"
}

download() {
    local url="$1" target="$2"
    if [[ ! -s "$target" ]]; then
        log "Downloading $(basename "$target")"
        mkdir -p "$(dirname "$target")"
        rm -f "$target.part"
        if ! curl --fail --location --silent --show-error --retry 3 --retry-delay 2 \
            --output "$target.part" "$url"; then
            rm -f "$target.part"
            die "Download of $url failed."
        fi
        mv "$target.part" "$target"
        chmod +x "$target"
    fi
}

# ----------------------------------------------------------------------------- build steps

publish() {
    local arch="$1" out="$2"
    log "Publishing $(dotnet_rid "$arch")"
    rm -rf "$out"
    dotnet publish "$PROJECT" \
        --configuration Release \
        --runtime "$(dotnet_rid "$arch")" \
        --self-contained true \
        --output "$out" \
        -p:Version="$VERSION" \
        -p:DebugType=None \
        -p:DebugSymbols=false \
        --nologo --verbosity quiet
}

# Lays out the files shared by the .deb and the Arch package under $root.
stage_system_install() {
    local publish_dir="$1" root="$2"
    mkdir -p "$root$INSTALL_DIR" "$root/usr/bin" \
        "$root/usr/share/applications" "$root/usr/share/icons/hicolor/256x256/apps"
    cp -a "$publish_dir/." "$root$INSTALL_DIR/"
    ln -sf "$INSTALL_DIR/$APP_EXECUTABLE" "$root/usr/bin/$APP_NAME"
    install -m 644 "$ASSETS_DIR/daemonic.desktop" "$root/usr/share/applications/$APP_NAME.desktop"
    install -m 644 "$ASSETS_DIR/daemonic.png" "$root/usr/share/icons/hicolor/256x256/apps/$APP_NAME.png"
}

build_deb() {
    local arch="$1" publish_dir="$2"
    local root="$WORK_DIR/deb-$arch"
    local output="$OUTPUT_DIR/${APP_NAME}_${VERSION}_${arch}.deb"
    log "Building $(basename "$output")"

    rm -rf "$root"
    stage_system_install "$publish_dir" "$root"
    mkdir -p "$root/DEBIAN"
    local size
    size="$(du -sk --exclude=DEBIAN "$root" | cut -f1)"
    cat > "$root/DEBIAN/control" << EOF
Package: $APP_NAME
Version: $VERSION
Architecture: $arch
Maintainer: $MAINTAINER
Homepage: $HOMEPAGE
Section: admin
Priority: optional
Installed-Size: $size
Depends: systemd, libc6, libfontconfig1, libx11-6, libice6, libsm6, libicu78 | libicu76 | libicu74 | libicu72 | libicu70 | libicu67
Recommends: pkexec | policykit-1
Description: $DESCRIPTION
 Daemonic lists system and user services, starts, stops and restarts them,
 enables or disables them, follows their journal logs and creates new
 service units. Privileged actions are authorized through polkit.
EOF
    dpkg-deb --root-owner-group -Zxz --build "$root" "$output" > /dev/null
}

build_pacman() {
    local arch="$1" publish_dir="$2"
    local carch
    carch="$(pacman_arch "$arch")"
    local dir="$WORK_DIR/pacman-$arch"
    log "Building ${APP_NAME}-${VERSION}-1-${carch}.pkg.tar.zst"

    rm -rf "$dir"
    mkdir -p "$dir"

    # makepkg takes the target architecture from its config, so build with a copy that overrides it.
    cp /etc/makepkg.conf "$dir/makepkg.conf"
    cat >> "$dir/makepkg.conf" << EOF
CARCH="$carch"
CHOST="$carch-pc-linux-gnu"
PKGEXT='.pkg.tar.zst'
EOF

    cat > "$dir/PKGBUILD" << EOF
pkgname=$APP_NAME
pkgver=${VERSION//-/_}
pkgrel=1
pkgdesc="$DESCRIPTION"
arch=('x86_64' 'aarch64')
url="$HOMEPAGE"
license=('custom')
depends=('systemd' 'polkit' 'fontconfig' 'libx11' 'libice' 'libsm' 'icu')
# Prebuilt .NET binaries: stripping would break them (and fails for foreign architectures).
options=('!strip' '!debug')

package() {
    cp -a "$dir/root/." "\$pkgdir/"
}
EOF

    stage_system_install "$publish_dir" "$dir/root"
    (
        cd "$dir"
        PKGDEST="$OUTPUT_DIR" SRCDEST="$dir" BUILDDIR="$dir/build" \
            makepkg --config "$dir/makepkg.conf" --force --nodeps --noconfirm --noprogressbar > "$dir/makepkg.log" 2>&1 \
            || { cat "$dir/makepkg.log" >&2; die "makepkg failed for $carch"; }
    )
}

build_appimage() {
    local arch="$1" publish_dir="$2"
    local target_arch
    target_arch="$(appimage_arch "$arch")"
    local appdir="$WORK_DIR/appimage-$arch/Daemonic.AppDir"
    local output="$OUTPUT_DIR/Daemonic-${VERSION}-${target_arch}.AppImage"
    log "Building $(basename "$output")"

    local host_arch
    host_arch="$(uname -m)"
    local tool="$CACHE_DIR/appimagetool-$host_arch.AppImage"
    local runtime="$CACHE_DIR/runtime-$target_arch"
    download "$APPIMAGETOOL_URL/appimagetool-$host_arch.AppImage" "$tool"
    download "$RUNTIME_URL/runtime-$target_arch" "$runtime"

    rm -rf "$(dirname "$appdir")"
    mkdir -p "$appdir/usr/lib/$APP_NAME" "$appdir/usr/share/applications" "$appdir/usr/share/icons/hicolor/256x256/apps"
    cp -a "$publish_dir/." "$appdir/usr/lib/$APP_NAME/"
    install -m 644 "$ASSETS_DIR/daemonic.desktop" "$appdir/$APP_NAME.desktop"
    install -m 644 "$ASSETS_DIR/daemonic.desktop" "$appdir/usr/share/applications/$APP_NAME.desktop"
    install -m 644 "$ASSETS_DIR/daemonic.png" "$appdir/$APP_NAME.png"
    install -m 644 "$ASSETS_DIR/daemonic.png" "$appdir/usr/share/icons/hicolor/256x256/apps/$APP_NAME.png"
    ln -sf "$APP_NAME.png" "$appdir/.DirIcon"
    cat > "$appdir/AppRun" << EOF
#!/bin/sh
HERE="\$(dirname "\$(readlink -f "\$0")")"
exec "\$HERE/usr/lib/$APP_NAME/$APP_EXECUTABLE" "\$@"
EOF
    chmod 755 "$appdir/AppRun"

    # APPIMAGE_EXTRACT_AND_RUN lets appimagetool run without FUSE.
    APPIMAGE_EXTRACT_AND_RUN=1 ARCH="$target_arch" \
        "$tool" --no-appstream --runtime-file "$runtime" "$appdir" "$output" \
        > "$WORK_DIR/appimage-$arch/appimagetool.log" 2>&1 \
        || { cat "$WORK_DIR/appimage-$arch/appimagetool.log" >&2; die "appimagetool failed for $target_arch"; }
}

# ----------------------------------------------------------------------------- main

require dotnet dpkg-deb makepkg fakeroot curl

LAST_VERSION="$(dotnet msbuild "$PROJECT" -getProperty:Version)"
if [[ $# -ge 1 ]]; then
    VERSION="$1"
elif [[ -t 0 ]]; then
    log "Last version: $LAST_VERSION"
    read -r -p "    New version [$LAST_VERSION]: " VERSION
    VERSION="${VERSION:-$LAST_VERSION}"
else
    die "No version given. Pass it as an argument when not running interactively."
fi
[[ "$VERSION" =~ ^[0-9][0-9A-Za-z.+~-]*$ ]] || die "Invalid version '$VERSION'"

if [[ "$VERSION" != "$LAST_VERSION" ]]; then
    # Keep the project's line endings: only the text between the tags is replaced.
    sed -i -E "s|<Version>[^<]*</Version>|<Version>$VERSION</Version>|" "$PROJECT"
    log "Updated version in ${PROJECT#"$REPO_ROOT/"}: $LAST_VERSION -> $VERSION"
fi

[[ -f "$REPO_ROOT/lib/FileLib/FileLib/FileLib.csproj" && -f "$REPO_ROOT/lib/LoggerLib/LoggerLib/LoggerLib.csproj" ]] \
    || die "Submodules are missing. Run: git submodule update --init"

log "Clearing ${OUTPUT_DIR#"$REPO_ROOT/"}"
mkdir -p "$OUTPUT_DIR" "$WORK_DIR" "$CACHE_DIR"
find "$OUTPUT_DIR" -mindepth 1 ! -name .gitkeep -exec rm -rf {} +

log "Building Daemonic $VERSION for: $ARCHS"

for arch in $ARCHS; do
    publish_dir="$WORK_DIR/publish-$arch"
    publish "$arch" "$publish_dir"
    build_deb "$arch" "$publish_dir"
    build_pacman "$arch" "$publish_dir"
    build_appimage "$arch" "$publish_dir"
done

log "Done. Packages in ${OUTPUT_DIR#"$REPO_ROOT/"}:"
find "$OUTPUT_DIR" -maxdepth 1 -type f ! -name .gitkeep -printf '    %f  (%s bytes)\n' | sort
