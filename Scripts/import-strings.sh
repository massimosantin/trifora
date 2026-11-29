#!/bin/bash
# Copies Bifora's translations into Trifora, so that the two apps say the
# same things. The keys are the Italian texts, as in Bifora; texts that only
# Trifora uses go in src/Trifora.Core/Resources/<language>.trifora.strings.
#
#   Scripts/import-strings.sh [path of the Bifora checkout]   # default ../Bifora
set -euo pipefail

cd "$(dirname "$0")/.."
bifora="${1:-../Bifora}"
for language in en it; do
    source="$bifora/Resources/$language.lproj/Localizable.strings"
    [ -f "$source" ] || { echo "Not found: $source"; exit 1; }
    cp "$source" "src/Trifora.Core/Resources/$language.strings"
done
echo "Imported from $(git -C "$bifora" log -1 --format='%h (%ad)' --date=short)."
echo "Update the Bifora commit in docs/PARITY.md."
