#!/bin/bash
set -euo pipefail
IFS=$'\n\t'

# Puts the programs on the PATH, so the commands in the README are the commands you type.
#
#   ./scripts/install.sh                       # builds the checkout and installs both programs
#   ./scripts/install.sh --only mcp            # just the MCP server
#   ./scripts/install.sh --from <tgz|zip>      # from a release archive you downloaded
#   ./scripts/install.sh --prefix ~/bin        # somewhere else than ~/.local/bin
#
# It installs `auto-ynab-csv` and `auto-ynab-csv-mcp`, never anything else, and says what it did and
# whether the place it chose is on your PATH. A build from source reflects the checkout as it is
# now, never an older package left in publish/.

cd "$(dirname "${BASH_SOURCE[0]}")/.."

prefix="${HOME}/.local/bin"
archive=""
only="all"

while [ "$#" -gt 0 ]; do
  case "$1" in
    --prefix) prefix="${2:?--prefix needs a directory}"; shift 2 ;;
    --from)   archive="${2:?--from needs an archive}"; shift 2 ;;
    --only)   only="${2:?--only needs all, cli or mcp}"; shift 2 ;;
    -h|--help)
      echo "usage: ./scripts/install.sh [--prefix DIR] [--from ARCHIVE] [--only all|cli|mcp]"
      exit 0
      ;;
    *) echo "unknown argument: $1" >&2; exit 2 ;;
  esac
done

case "$only" in
  all) programs=(auto-ynab-csv auto-ynab-csv-mcp) ;;
  cli) programs=(auto-ynab-csv) ;;
  mcp) programs=(auto-ynab-csv-mcp) ;;
  *) echo "unknown --only: $only (expected all, cli or mcp)" >&2; exit 2 ;;
esac

case "$(uname -s)" in
  Darwin) rid="osx-$( [ "$(uname -m)" = "arm64" ] && echo arm64 || echo x64 )" ;;
  Linux)  rid="linux-x64" ;;
  *)      rid="win-x64" ;;
esac

publish() { # project, rid, into
  dotnet publish "$1" -c Release -r "$2" --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:PublishTrimmed=false \
    -o "$3"
}

unpack=""
saved_locks=""
cleanup() {
  if [ -n "$unpack" ]; then
    rm -rf "$unpack"
  fi
  if [ -n "$saved_locks" ]; then
    # Publishing with a runtime writes it into the lock files; keep the checkout's own versions.
    while IFS= read -r lock; do
      [ -f "$saved_locks/$lock" ] && cp -p "$saved_locks/$lock" "$lock"
    done < <(cd "$saved_locks" && find . -name packages.lock.json | sed 's|^\./||')
    rm -rf "$saved_locks"
  fi
}
trap cleanup EXIT

staged=""
if [ -n "$archive" ]; then
  # A downloaded release archive holds one folder with the programs inside it.
  unpack="$(mktemp -d)"
  case "$archive" in
    *.zip) unzip -q "$archive" -d "$unpack" ;;
    *.tgz|*.tar.gz) tar xzf "$archive" -C "$unpack" ;;
    *) echo "not an archive this knows how to open: $archive" >&2; exit 2 ;;
  esac
  staged="$(dirname "$(find "$unpack" -type f \( -name auto-ynab-csv -o -name auto-ynab-csv.exe \) | head -n1)")"
else
  version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' AutoYnabCsv.ConsoleApp/AutoYnabCsv.ConsoleApp.csproj | head -n1)"
  version="${version:-0.0.0}"
  staged="publish/$version/auto-ynab-csv-$version-$rid"

  saved_locks="$(mktemp -d)"
  while IFS= read -r lock; do
    mkdir -p "$saved_locks/$(dirname "$lock")"
    cp -p "$lock" "$saved_locks/$lock"
  done < <(find . -maxdepth 2 -name packages.lock.json -not -path './.git/*')

  echo "== building $rid from this checkout (this builds, it does not download)"
  for program in "${programs[@]}"; do
    case "$program" in
      auto-ynab-csv)     publish AutoYnabCsv.ConsoleApp "$rid" "$staged" ;;
      auto-ynab-csv-mcp) publish AutoYnabCsv.Mcp "$rid" "$staged" ;;
    esac
  done
  rm -f "$staged"/*.pdb
fi

if [ -z "$staged" ] || [ ! -d "$staged" ]; then
  echo "could not find the programs to install; pass --from <archive> or run ./scripts/install.sh" >&2
  exit 1
fi

mkdir -p "$prefix"
installed=()
for program in "${programs[@]}"; do
  source="$staged/$program"
  [ -f "$source.exe" ] && source="$source.exe"
  if [ ! -f "$source" ]; then
    echo "missing from the package: $program" >&2
    exit 1
  fi
  cp -p -f "$source" "$prefix/"
  chmod +x "$prefix/$(basename "$source")"
  installed+=("$prefix/$(basename "$source")")
done

echo "installed:"
for path in "${installed[@]}"; do
  echo "  $path"
done

case ":${PATH}:" in
  *":$prefix:"*)
    echo
    echo "$prefix is on your PATH. Try: auto-ynab-csv --version"
    ;;
  *)
    echo
    echo "$prefix is NOT on your PATH. Add it once, in the shell you start your work in:"
    echo "  echo 'export PATH=\"$prefix:\$PATH\"' >> ~/.zshrc"
    echo "  source ~/.zshrc"
    echo
    echo "Until then, use the full path: $prefix/auto-ynab-csv --version"
    ;;
esac
