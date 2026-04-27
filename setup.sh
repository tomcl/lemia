#!/usr/bin/env bash
# decaslides prerequisite check (macOS / Linux)
# Run this before your first build:
#
#   ./setup.sh
#
# Each requirement is checked and a pass/fail is printed.
# Fix any failing items, then run this script again before building.

set -u

# ANSI colours when stdout is a terminal.
if [[ -t 1 ]]; then
    GREEN=$'\033[32m'; RED=$'\033[31m'; YELLOW=$'\033[33m'; CYAN=$'\033[36m'; GREY=$'\033[90m'; RESET=$'\033[0m'
else
    GREEN=""; RED=""; YELLOW=""; CYAN=""; GREY=""; RESET=""
fi

pass=true

write_check() {
    local label="$1" ok="$2" hint="$3"
    if [[ "$ok" == "true" ]]; then
        printf "  ${GREEN}[ OK ]${RESET}  %s\n" "$label"
    else
        printf "  ${RED}[FAIL]${RESET}  %s\n" "$label"
        printf "          ${YELLOW}--> %s${RESET}\n" "$hint"
        pass=false
    fi
}

want_command() {
    command -v "$1" >/dev/null 2>&1
}

case "$(uname -s)" in
    Darwin) platform_name="macOS" ;;
    Linux)  platform_name="Linux" ;;
    MINGW*|MSYS*|CYGWIN*)
        printf "\n  ${YELLOW}Detected a Windows shell (%s).${RESET}\n" "$(uname -s)"
        printf "  ${YELLOW}Run setup.ps1 from PowerShell instead — it has Windows-specific checks (PowerPoint COM, registry-based Pandoc detection).${RESET}\n\n"
        exit 1 ;;
    *)      platform_name="$(uname -s)" ;;
esac

printf "\n  ${CYAN}decaslides setup check (%s)${RESET}\n" "$platform_name"
printf "  ${CYAN}----------------------${RESET}\n\n"

# .NET 10 SDK (also accept 8/9 because the runtime can roll forward,
# matching the LangVersion set in build.fsproj).
dotnet_ok=false
if want_command dotnet; then
    if dotnet --list-sdks 2>/dev/null | awk '{print $1}' | grep -E '^(8|9|1[0-9])\.' >/dev/null; then
        dotnet_ok=true
    fi
fi
write_check ".NET 10 SDK" "$dotnet_ok" \
    "Download: https://dotnet.microsoft.com/download/dotnet/10.0  (or:  brew install --cask dotnet-sdk)"

# Pandoc — discovered via PATH; DECASLIDES_PANDOC overrides at runtime.
pandoc_ok=false
pandoc_path=""
if want_command pandoc; then
    pandoc_ok=true
    pandoc_path="$(command -v pandoc)"
fi
if [[ "$pandoc_ok" == "true" ]]; then
    write_check "Pandoc  [$pandoc_path]" "true" ""
else
    if [[ "$platform_name" == "macOS" ]]; then
        write_check "Pandoc" "false" "Install:  brew install pandoc"
    else
        write_check "Pandoc" "false" "Install:  apt install pandoc  (or your distro's package manager)  /  https://pandoc.org/installing.html"
    fi
fi

# Mermaid CLI (mmdc) — depends on Node + Chromium for headless render.
mmdc_ok=false
mmdc_path=""
if want_command mmdc; then
    mmdc_ok=true
    mmdc_path="$(command -v mmdc)"
fi
if [[ "$mmdc_ok" == "true" ]]; then
    write_check "Mermaid CLI  [$mmdc_path]" "true" ""
else
    if [[ "$platform_name" == "macOS" ]]; then
        write_check "Mermaid CLI" "false" \
            "Install:  brew install mermaid-cli  (or:  npm install -g @mermaid-js/mermaid-cli)"
    else
        write_check "Mermaid CLI" "false" \
            "Install Node.js, then:  npm install -g @mermaid-js/mermaid-cli"
    fi
fi

# Mermaid CLI under-the-hood needs a headless Chromium. Puppeteer's bundled
# download can fail behind firewalls or on Apple Silicon. Check that *something*
# Chromium-shaped is reachable.
chromium_ok=false
chromium_hint=""
if [[ -n "${PUPPETEER_EXECUTABLE_PATH:-}" && -x "${PUPPETEER_EXECUTABLE_PATH}" ]]; then
    chromium_ok=true
elif want_command chromium || want_command "Google Chrome" || want_command google-chrome; then
    chromium_ok=true
elif [[ -d "/Applications/Google Chrome.app" || -d "/Applications/Chromium.app" ]]; then
    chromium_ok=true
fi
if [[ "$chromium_ok" == "false" ]]; then
    if [[ "$platform_name" == "macOS" ]]; then
        chromium_hint="Mermaid uses headless Chromium. If the bundled Puppeteer download fails:  brew install --cask chromium  then  export PUPPETEER_EXECUTABLE_PATH=/Applications/Chromium.app/Contents/MacOS/Chromium"
    else
        chromium_hint="Mermaid uses headless Chromium. If the bundled download fails: install chromium via your package manager and set PUPPETEER_EXECUTABLE_PATH."
    fi
fi
write_check "Headless Chromium for Mermaid" "$chromium_ok" "$chromium_hint"

# Microsoft PowerPoint COM is Windows-only; we surface this as a soft note here.
write_check "Microsoft PowerPoint (skipped — Windows-only feature)" "true" ""

# Slide template.
script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
template_path="$script_dir/template/reference.pptx"
if [[ -f "$template_path" ]]; then
    write_check "Slide template  [template/reference.pptx]" "true" ""
else
    write_check "Slide template  [template/reference.pptx]" "false" \
        "The file template/reference.pptx must be present in the repository"
fi

printf "\n"

if [[ "$pass" == "true" ]]; then
    printf "  ${GREEN}All checks passed. Build the sample decks with:${RESET}\n\n"
    printf "      dotnet run\n\n"
    printf "  ${GREY}Generated slides appear under  out/${RESET}\n"
else
    printf "  ${RED}One or more checks failed.${RESET}\n"
    printf "  ${YELLOW}Fix the items marked [FAIL] above, then run this script again.${RESET}\n"
    printf "  ${GREY}Once all checks pass, run:  dotnet run${RESET}\n"
fi

printf "\n"

if [[ "$pass" == "true" ]]; then exit 0; else exit 1; fi
