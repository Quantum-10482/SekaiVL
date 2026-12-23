#!/usr/bin/env bash
# ReSekai 共用代码：下面每个目录在列出的端里必须完全一样（端 = ProjectSettings 的产品名）。
#   Tools/resekai-common.sh sync <其他端的工作树>...   把本工作树的共用代码原样复制过去并 git add（不提交）
#   Tools/resekai-common.sh check [分支...]             比较各分支已提交的共用代码，默认比较已推送的开发分支
set -euo pipefail
SHARED=(
  "Assets/Scripts/Assembly-CSharp/ReSekai.Common:SekaiVL SekaiCP SekaiMV SekaiST SekaiSL SekaiMS SekaiCL"
  "Assets/Scripts/Assembly-CSharp/ReSekai.Player:SekaiVL SekaiMV SekaiCL"
  "Assets/Scripts/Assembly-CSharp/ReSekai.VR:SekaiVL SekaiMS SekaiCL"
  "Assets/Plugins/OpenVR:SekaiVL SekaiMS SekaiCL"
)
SELF=Tools/resekai-common.sh
SETTINGS=ProjectSettings/ProjectSettings.asset
root=$(git rev-parse --show-toplevel)
product() { sed -n 's/^  productName: //p' | tr -d '"\r' | head -1; }
has() { [[ " $2 " == *" $1 "* ]]; }
cmd=${1:-}
shift || true
case "$cmd" in
  sync)
    src=$(product < "$root/$SETTINGS")
    for t in "$@"; do
      p=$(product < "$t/$SETTINGS")
      paths=("$SELF")
      for entry in "${SHARED[@]}"; do
        dir=${entry%%:*}
        has "$p" "${entry#*:}" || continue
        # Only what this end has itself (from SekaiCP there is no ReSekai.Player to copy, and the target's must stay).
        has "$src" "${entry#*:}" || continue
        rm -rf "${t:?}/$dir"
        cp -a "$root/$dir" "$t/$dir"
        cp "$root/$dir.meta" "$t/$dir.meta"
        paths+=("$dir" "$dir.meta")
      done
      mkdir -p "$t/Tools"
      cp "$root/$SELF" "$t/$SELF"
      git -C "$t" add -A -- "${paths[@]}"
      echo "$t（$p）：$(git -C "$t" diff --cached --name-only -- "${paths[@]}" | wc -l) 个文件有变化"
    done
    ;;
  check)
    [ $# -gt 0 ] || set -- origin/vl-lite-dev origin/cp-lite-dev origin/mv-lite-dev origin/st-lite-dev origin/sl-lite-dev origin/ms-lite-dev
    status=0
    for entry in "${SHARED[@]}" "$SELF:*"; do
      dir=${entry%%:*}
      first=""
      for b in "$@"; do
        p=$(git -C "$root" show "$b:$SETTINGS" | product)
        [ "${entry#*:}" = "*" ] || has "$p" "${entry#*:}" || continue
        h=$(git -C "$root" rev-parse "$b:$dir" 2>/dev/null || echo 缺失)
        [ "$dir" = "$SELF" ] || h="$h $(git -C "$root" rev-parse "$b:$dir.meta" 2>/dev/null || echo 缺失)"
        echo "$dir  $b  $h"
        if [ -z "$first" ]; then first=$h; elif [ "$h" != "$first" ]; then status=1; fi
      done
    done
    [ $status -eq 0 ] && echo "一致" || echo "不一致"
    exit $status
    ;;
  *)
    sed -n '2,4p' "$0"
    exit 2
    ;;
esac
