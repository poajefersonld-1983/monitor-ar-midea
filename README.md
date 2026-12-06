# Monitor Ar Midea

Monitoramento e controle de aparelhos Midea pelo Home Assistant no KDE Plasma 6 e no Windows 11. A versão 1.1.2 permite escolher cinco alturas da aleta, do topo à base, e ajustar a direção horizontal nos aparelhos compatíveis.

## Windows 11

Abra `MonitorArMidea.exe`. Para atualizar uma instalação, encerre a versão aberta pelo menu do ícone, substitua o executável e abra novamente. Para compilar pelo código-fonte, abra o PowerShell na pasta do projeto e execute `.\compilar.ps1`.

## KDE Plasma 6

Na raiz do projeto, execute `bash linux/instalar.sh` e adicione o widget **Monitor Ar Midea** ao painel. Se a versão anterior ainda estiver em uso, encerre e inicie a sessão do Plasma.

Em ambas as versões, use **Configurar HA** para informar o endereço e o token do Home Assistant. As posições ficam disponíveis para aparelhos ligados com os seletores de direção expostos pelo Home Assistant.
