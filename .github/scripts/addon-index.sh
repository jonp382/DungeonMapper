#!/usr/bin/env bash
# the Addons release (tag addons-index): the newest zip of every released addon
# and addons.json, the index the app's addon browser reads. run by
# .github/workflows/addon-release.yml after every addon tag (<id>-v<version>).
#
# every run rebuilds the whole index from the tags, so a run GitHub cancels
# (one pending run per group) loses nothing: the run after it sees every tag.
# a version already in the index is kept as it is; a new one must pass the
# load check first, or the addon stays at its old version and the run fails.
#
# env: APP     a built DungeonMapper, for --check-plugins
#      REPO    owner/name (default $GITHUB_REPOSITORY)
#      OUT     where zips, addons.json and the release text go (default dist)
#      DRY_RUN 1: no GitHub calls; the current index is $CURRENT if given
set -euo pipefail

RELEASE=addons-index
KEEP_CHANGES=10 # versions of changes kept per addon
OUT=${OUT:-dist}
REPO=${REPO:-${GITHUB_REPOSITORY:-owner/DungeonMapper}}
BASE="https://github.com/$REPO/releases/download/$RELEASE"
mkdir -p "$OUT"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

dry() { [ -n "${DRY_RUN:-}" ]; }
fail() { echo "::error::$*"; failed=1; }
failed=0

# ---- the release as it is ----
if dry; then
  echo "(dry run) no GitHub calls"
  if [ -n "${CURRENT:-}" ]; then cp "$CURRENT" "$work/current.json"; else echo '{"format":1,"addons":[]}' > "$work/current.json"; fi
  jq -r '.addons[].file' "$work/current.json" > "$work/assets.txt"
else
  if ! gh release view "$RELEASE" --repo "$REPO" > /dev/null 2>&1; then
    echo "creating the $RELEASE release"
    gh release create "$RELEASE" --repo "$REPO" --target "$(git rev-parse HEAD)" \
      --title "Addons" --notes "addons, filled in by the addon release workflow" --latest=false
  fi
  gh release view "$RELEASE" --repo "$REPO" --json assets -q '.assets[].name' > "$work/assets.txt"
  if ! gh release download "$RELEASE" --repo "$REPO" -p addons.json -O "$work/current.json" 2> /dev/null; then
    echo '{"format":1,"addons":[]}' > "$work/current.json"
  fi
fi

# ---- the addons that have tags, and each one's newest ----
declare -A latest
for t in $(git tag -l '*-v*'); do
  id="${t%-v*}"
  [ -n "${latest[$id]:-}" ] && continue
  latest[$id]=$(git tag -l "$id-v*" --sort=-v:refname | head -1)
done
ids=$(printf '%s\n' "${!latest[@]}" | sort)
[ -z "$ids" ] && { echo "no addon tags"; ids=""; }

manifest() { git show "$1:addons/$2/plugin.json" 2> /dev/null; }

# an addon at its newest tag, and what it requires at theirs, into a folder
gather() { # dir id
  local dir=$1 todo=("$2") id tag
  while [ ${#todo[@]} -gt 0 ]; do
    id="${todo[0]}"; todo=("${todo[@]:1}")
    [ -d "$dir/$id" ] && continue
    tag="${latest[$id]:-}"
    if [ -z "$tag" ]; then echo "requires $id, which has no release"; return 1; fi
    git archive --format=tar --prefix="$id/" "$tag:addons/$id" | tar -x -C "$dir"
    while IFS= read -r dep; do [ -n "$dep" ] && todo+=("$dep"); done \
      < <(jq -r '.requires // [] | .[]' "$dir/$id/plugin.json")
  done
}

# an addon's last versions: tag message and the commits that touched it
changes() { # id
  local id=$1 tags i t prev range msg commits out='[]'
  mapfile -t tags < <(git tag -l "$id-v*" --sort=-v:refname)
  for ((i = 0; i < ${#tags[@]} && i < KEEP_CHANGES; i++)); do
    t=${tags[$i]}; prev=${tags[$((i + 1))]:-}
    msg=""
    [ "$(git cat-file -t "$t")" = "tag" ] && msg=$(git tag -l --format='%(contents)' "$t")
    range=$t; [ -n "$prev" ] && range="$prev..$t"
    commits=$(git log --no-merges --reverse --pretty='%s' "$range" -- "addons/$id" | jq -R . | jq -s .)
    out=$(jq --arg v "${t##*-v}" --arg date "$(git log -1 --format=%cs "$t")" --arg notes "$msg" --argjson commits "$commits" \
      '. + [{version: $v, date: $date, notes: ($notes | sub("\\s+$"; "")), commits: $commits}]' <<< "$out")
  done
  echo "$out"
}

entries="$work/entries.jsonl"
: > "$entries"
new_files=()

for id in $ids; do
  tag=${latest[$id]}
  version=${tag##*-v}
  old=$(jq -c --arg id "$id" '.addons[] | select(.id == $id)' "$work/current.json")
  keep_old() { [ -n "$old" ] && echo "$old" >> "$entries" && echo "  $id stays at $(jq -r .version <<< "$old")"; true; }

  echo "== $id: $tag"
  if ! m=$(manifest "$tag" "$id") || ! jq -e . > /dev/null 2>&1 <<< "$m"; then
    fail "$tag: addons/$id/plugin.json is missing or not json at that tag"; keep_old; continue
  fi
  if [ "$(jq -r '.id // ""' <<< "$m")" != "$id" ] || [ "$(jq -r '.version // ""' <<< "$m")" != "$version" ]; then
    fail "$tag: plugin.json says $(jq -r '.id' <<< "$m") $(jq -r '.version' <<< "$m"), the tag says $id $version"; keep_old; continue
  fi

  # the zip: kept when this version is already released, made and checked when new
  file="$tag.zip"
  if [ -n "$old" ] && [ "$(jq -r .version <<< "$old")" = "$version" ] && grep -qxF "$(jq -r .file <<< "$old")" "$work/assets.txt"; then
    file=$(jq -r .file <<< "$old"); size=$(jq -r .size <<< "$old"); sha=$(jq -r .sha256 <<< "$old")
    echo "  already released"
  else
    dir="$work/check-$id"; mkdir -p "$dir"
    if ! why=$(gather "$dir" "$id"); then fail "$tag: $why"; keep_old; continue; fi
    echo "  checking with: $(ls "$dir" | tr '\n' ' ')"
    set +e
    "$APP" --check-plugins "$dir" | tee "$work/check-$id.log"
    code=${PIPESTATUS[0]}
    set -e
    if [ "$code" -ne 0 ] || ! grep -q "^$id: ok" "$work/check-$id.log"; then
      fail "$tag did not load, see the log above"; keep_old; continue
    fi
    git archive --format=zip --prefix="$id/" -o "$OUT/$file" "$tag:addons/$id"
    size=$(stat -c %s "$OUT/$file"); sha=$(sha256sum "$OUT/$file" | cut -d' ' -f1)
    new_files+=("$OUT/$file")
    echo "  new: $file ($size bytes)"
  fi

  jq -c -n --argjson m "$m" --arg tag "$tag" --arg file "$file" --arg url "$BASE/$file" \
    --argjson size "$size" --arg sha "$sha" --argjson changes "$(changes "$id")" '{
      id: $m.id, name: ($m.name // $m.id), version: $m.version,
      description: ($m.description // ""), author: ($m.author // ""), api: $m.api,
      requires: ($m.requires // []), optional: ($m.optional // []),
      tag: $tag, file: $file, url: $url, size: $size, sha256: $sha, changes: $changes
    }' >> "$entries"
done

# ---- the index, and the release text from it ----
jq -s --arg at "$(date -u +%Y-%m-%dT%H:%M:%SZ)" '{format: 1, updated: $at, addons: (sort_by(.id))}' "$entries" > "$OUT/addons.json"

{
  echo "Addons for DungeonMapper. The app's addon browser installs and updates these. To install one by hand, unzip it into the \`plugins\` folder next to DungeonMapper and switch it on in settings > plugins."
  echo
  echo "| addon | version | requires | |"
  echo "|---|---|---|---|"
  jq -r '.addons[] | "| \(.name) | \(.version) | \(.requires | join(", ")) | \(.description | gsub("\n"; " ")) |"' "$OUT/addons.json"
  echo
  jq -r '.addons[] | "### \(.name) \(.version)\n\n\(.changes[0].notes // "")\n\n\(.changes[0].commits | map("- " + .) | join("\n"))\n"' "$OUT/addons.json"
  echo "Ignore the \"Source code\" downloads below: GitHub adds them to every release, and here they are an old copy of the repo."
} > "$OUT/release.md"

echo "== addons.json"
cat "$OUT/addons.json"

# ---- publish: new zips, then the index that points at them, then drop the replaced zips ----
stale=$(comm -23 <(grep '\.zip$' "$work/assets.txt" | sort) <(jq -r '.addons[].file' "$OUT/addons.json" | sort))
if dry; then
  echo "(dry run) would upload: ${new_files[*]:-nothing new} and addons.json"
  echo "(dry run) would remove: ${stale:-nothing}"
else
  [ ${#new_files[@]} -gt 0 ] && gh release upload "$RELEASE" --repo "$REPO" --clobber "${new_files[@]}"
  gh release upload "$RELEASE" --repo "$REPO" --clobber "$OUT/addons.json"
  gh release edit "$RELEASE" --repo "$REPO" --title "Addons" --notes-file "$OUT/release.md"
  for a in $stale; do gh release delete-asset "$RELEASE" "$a" --repo "$REPO" --yes; done
fi

exit $failed
