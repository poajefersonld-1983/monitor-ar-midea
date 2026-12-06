#!/usr/bin/env bash
set -euo pipefail

DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PKG="$DIR/plasmoid"
ID="io.github.poajefersonld1983.monitor-ar-midea"

if kpackagetool6 --type Plasma/Applet --show "$ID" >/dev/null 2>&1; then
    kpackagetool6 --type Plasma/Applet --upgrade "$PKG"
    echo "Plasmoid $ID atualizado com sucesso."
else
    kpackagetool6 --type Plasma/Applet --install "$PKG"
    echo "Plasmoid $ID instalado com sucesso."
fi

echo "Para adicionar ao painel: clique com o botão direito no painel -> Adicionar Widgets -> Monitor Ar Midea."
