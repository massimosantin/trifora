#!/bin/bash
# Builds Trifora on the Mac for the VMs and puts it in the shared folder,
# ready to launch: no SDK needed in the VM.
#
#   Scripts/publish-vm.sh                    # win-arm64 and linux-arm64
#   Scripts/publish-vm.sh win-x64 linux-x64  # any runtime identifiers
#   CONFIGURATION=Release Scripts/publish-vm.sh
#
# Self-contained, not Native AOT: AOT cannot build for another system.
set -euo pipefail

cd "$(dirname "$0")/.."
# vm.env gives the defaults; a value already set when the script starts wins.
preset_share="${TRIFORA_VM_SHARE:-}" preset_windows="${TRIFORA_WINDOWS_SSH:-}" preset_linux="${TRIFORA_LINUX_SSH:-}"
[ -f Scripts/vm.env ] && source Scripts/vm.env
TRIFORA_VM_SHARE="${preset_share:-${TRIFORA_VM_SHARE:-}}"
TRIFORA_WINDOWS_SSH="${preset_windows:-${TRIFORA_WINDOWS_SSH:-}}"
TRIFORA_LINUX_SSH="${preset_linux:-${TRIFORA_LINUX_SSH:-}}"
share="${TRIFORA_VM_SHARE:?Set TRIFORA_VM_SHARE in Scripts/vm.env (see vm.env.example)}"
configuration="${CONFIGURATION:-Debug}"
runtimes=("$@")
[ ${#runtimes[@]} -eq 0 ] && runtimes=(win-arm64 linux-arm64)

for rid in "${runtimes[@]}"; do
    out="$share/$rid"
    echo "==> $rid ($configuration) -> $out"
    rm -rf "$out"
    dotnet publish src/Trifora.App/Trifora.App.csproj \
        --configuration "$configuration" \
        --runtime "$rid" \
        --self-contained \
        --output "$out" \
        -p:PublishAot=false \
        --nologo --verbosity quiet
done

echo
echo "Launch in the VM:"
for rid in "${runtimes[@]}"; do
    case "$rid" in
        win-*) echo "  $rid:   Trifora.exe in the shared folder's $rid subfolder" ;;
        *)     echo "  $rid: ./Trifora in the shared folder's $rid subfolder (chmod +x if needed)" ;;
    esac
done
