#!/bin/bash
set -euo pipefail

# Unity 内执行导表时，PATH 可能不包含 dotnet。
export PATH="$PATH:/usr/local/share/dotnet"

SCRIPT_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
WORKSPACE=$(dirname "$SCRIPT_DIR")
BIN_DIR="$WORKSPACE/Assets/Res/LubanData/Bin"
STAGING=$(mktemp -d "${TMPDIR:-/tmp}/chainsix-luban.XXXXXXXX")
trap 'rm -r -- "$STAGING"' EXIT

dotnet "$WORKSPACE/Tools/Luban/Luban.dll" \
    -t client \
    -c cs-bin \
    -d bin \
    -d json \
    --conf "$SCRIPT_DIR/luban.conf" \
    --customTemplateDir "$SCRIPT_DIR/Templates" \
    -x "bin.outputDataDir=$STAGING" \
    -x "json.outputDataDir=$WORKSPACE/Assets/Res/LubanData/Json" \
    -x "outputCodeDir=$WORKSPACE/Assets/Scripts/Game/DataTable/Gen"

shopt -s nullglob
sources=("$STAGING"/*.bytes)
if [ "${#sources[@]}" -eq 0 ]; then
    printf '%s\n' '导表失败，未生成二进制配置表。' >&2
    exit 1
fi

# 沿用已有表的目录和 .meta，避免导表改变它的分组和 GUID。
DEFAULT_BIN_DIR="$BIN_DIR"
if [ -d "$BIN_DIR/Global" ] || [ -d "$BIN_DIR/SixLine" ]; then
    DEFAULT_BIN_DIR="$BIN_DIR/Global"
fi
destinations=()
for source in "${sources[@]}"; do
    name=${source##*/}
    matches=("$BIN_DIR"/*/"$name")
    if [ -f "$BIN_DIR/$name" ]; then
        matches+=("$BIN_DIR/$name")
    fi
    if [ "${#matches[@]}" -gt 1 ]; then
        printf '二进制配置表在多个目录中重名：%s\n' "$name" >&2
        exit 1
    fi
    destinations+=("${matches[0]:-$DEFAULT_BIN_DIR/$name}")
done

mkdir -p "$DEFAULT_BIN_DIR"
for index in "${!sources[@]}"; do
    source=${sources[index]}
    destination=${destinations[index]}
    if ! cmp -s "$source" "$destination"; then
        cp "$source" "$destination"
    fi
done

for table in "$BIN_DIR"/*.bytes "$BIN_DIR"/*/*.bytes; do
    if [ ! -f "$STAGING/${table##*/}" ]; then
        rm -- "$table"
        if [ -f "$table.meta" ]; then
            rm -- "$table.meta"
        fi
    fi
done
