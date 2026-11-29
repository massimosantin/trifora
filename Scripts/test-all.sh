#!/bin/bash
# Runs the tests on the Mac and, over SSH, in the Windows and Linux VMs.
# The VMs get a copy of the working tree (tracked and new files, as git
# sees them), so uncommitted changes are tested too. Each VM needs the
# .NET 10 SDK and an SSH server: see Scripts/vm.env.example.
#
#   Scripts/test-all.sh            # Mac + every VM configured in vm.env
#   Scripts/test-all.sh linux      # only some of: mac windows linux
set -uo pipefail

cd "$(dirname "$0")/.."
# vm.env gives the defaults; a value already set when the script starts wins.
preset_share="${TRIFORA_VM_SHARE:-}" preset_windows="${TRIFORA_WINDOWS_SSH:-}" preset_linux="${TRIFORA_LINUX_SSH:-}"
[ -f Scripts/vm.env ] && source Scripts/vm.env
TRIFORA_VM_SHARE="${preset_share:-${TRIFORA_VM_SHARE:-}}"
TRIFORA_WINDOWS_SSH="${preset_windows:-${TRIFORA_WINDOWS_SSH:-}}"
TRIFORA_LINUX_SSH="${preset_linux:-${TRIFORA_LINUX_SSH:-}}"
targets=("$@")
[ ${#targets[@]} -eq 0 ] && targets=(mac windows linux)

archive="$(mktemp -d)/trifora.tar"
git ls-files --cached --others --exclude-standard -z | xargs -0 tar -cf "$archive"

declare -a results=()
record() { results+=("$(printf '%-8s %s' "$1" "$2")"); }

run_mac() {
    echo "==> mac"
    if dotnet test; then record mac passed; else record mac FAILED; fi
}

run_linux() {
    local host="${TRIFORA_LINUX_SSH:-}"
    [ -z "$host" ] && { record linux skipped; return; }
    echo "==> linux ($host)"
    if scp -q "$archive" "$host:trifora.tar" &&
       ssh "$host" 'rm -rf ~/trifora && mkdir ~/trifora && tar -xf ~/trifora.tar -C ~/trifora && cd ~/trifora && dotnet test'
    then record linux passed; else record linux FAILED; fi
}

run_windows() {
    local host="${TRIFORA_WINDOWS_SSH:-}"
    [ -z "$host" ] && { record windows skipped; return; }
    echo "==> windows ($host)"
    # The default OpenSSH shell on Windows is cmd.exe; tar.exe ships with Windows 10 and 11.
    if scp -q "$archive" "$host:trifora.tar" &&
       ssh "$host" '(if exist trifora rmdir /s /q trifora) & mkdir trifora && tar -xf trifora.tar -C trifora && cd trifora && dotnet test'
    then record windows passed; else record windows FAILED; fi
}

for target in "${targets[@]}"; do
    case "$target" in
        mac) run_mac ;;
        linux) run_linux ;;
        windows) run_windows ;;
        *) echo "Unknown target: $target (use mac, windows, linux)"; exit 2 ;;
    esac
done
rm -rf "$(dirname "$archive")"

echo
printf '%s\n' "${results[@]}"
for line in "${results[@]}"; do [[ "$line" == *FAILED ]] && exit 1; done
exit 0
