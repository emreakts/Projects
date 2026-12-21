#!/bin/sh
# Fonts and background songs are large, so they are not stored in this repo.
# Copy them from the upstream project (MIT licensed) into resource/.
set -e
cd "$(dirname "$0")/.."
tmp=$(mktemp -d)
git clone --depth 1 --filter=blob:none --sparse https://github.com/harry0703/MoneyPrinterTurbo.git "$tmp"
git -C "$tmp" sparse-checkout set resource/fonts resource/songs
mkdir -p resource
cp -R "$tmp/resource/fonts" "$tmp/resource/songs" resource/
rm -rf "$tmp"
echo "Resources ready in resource/"
