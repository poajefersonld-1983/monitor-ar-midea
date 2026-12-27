# Monitor Ar Midea

Monitoramento e controle de aparelhos Midea pelo Home Assistant no KDE Plasma 6 e no Windows 11. A versão 1.1.2 permite escolher cinco alturas da aleta, do topo à base, e ajustar a direção horizontal nos aparelhos compatíveis.

## Windows 11

Abra `MonitorArMidea.exe`. Na versão 1.2.0 para Windows, arraste uma aba sobre outra para mudar a ordem dos ambientes ou clique com o botão direito na aba e escolha **Mover para o início**, **Mover para a esquerda** ou **Mover para a direita**. A ordem é salva automaticamente e também vale para o menu e a dica da barra de tarefas. Para atualizar uma instalação, encerre a versão aberta pelo menu do ícone, substitua o executável e abra novamente. Para compilar pelo código-fonte, abra o PowerShell na pasta do projeto e execute `.\compilar.ps1`.

## KDE Plasma 6

Na raiz do projeto, execute `bash linux/instalar.sh` e adicione o widget **Monitor Ar Midea** ao painel. Se a versão anterior ainda estiver em uso, encerre e inicie a sessão do Plasma. Na versão 1.2.0, arraste uma aba sobre outra para mudar a ordem dos ambientes ou clique com o botão direito na aba e escolha **Mover para o início**, **Mover para a esquerda** ou **Mover para a direita**. A ordem é salva automaticamente e também vale para a dica da barra de tarefas.

Em ambas as versões, use **Configurar HA** para informar o endereço e o token do Home Assistant. As posições ficam disponíveis para aparelhos ligados com os seletores de direção expostos pelo Home Assistant.

Na versão **1.2.1** (Windows e KDE Plasma), a leitura de potência em tempo real usa automaticamente o maior valor entre `potencia_em_tempo_real` e `potencia_do_compressor` (com fallback para nomes de entidades em inglês). Isso corrige aparelhos cujos modelos não constam na lista de exceções binárias do `midea-local` no Home Assistant (como `00000Q1A` e `00000Q1D`), evitando valores subestimados pela decodificação BCD, e continua usando a potência total completa automaticamente caso a integração seja corrigida no futuro.

## Imagens no KDE Plasma

### Na barra de tarefas

O widget mostra quantos aparelhos estão ligados e o consumo total disponível. Clique para abrir o painel de controle.

![Monitor Ar Midea na barra do KDE Plasma, com os aparelhos desligados e consumo total de 19,8 W](docs/imagens/01-widget-na-barra.png)

### Painel e controles das aletas

O painel escuro é uma captura da sessão do KDE. As três telas claras mostram o widget em execução com dados de demonstração, incluindo as respostas simuladas do Home Assistant.

| Painel aberto a partir da barra | Cinco alturas da aleta |
| --- | --- |
| <img src="docs/imagens/02-painel-aberto.png" width="390" alt="Painel aberto na Sala, com temperatura, ventilação e os controles de posição indisponíveis enquanto o aparelho está desligado"> | <img src="docs/imagens/03-posicao-vertical.png" width="390" alt="Cinco botões do topo à base, com a posição Topo selecionada e confirmada na demonstração"> |

| Posições horizontais | Aplicar a todos os aparelhos ligados |
| --- | --- |
| <img src="docs/imagens/04-posicao-horizontal.png" width="390" alt="Menu de posições horizontais da aleta aberto, da esquerda à direita"> | <img src="docs/imagens/05-todos-os-ligados.png" width="390" alt="Modo Todos os ligados com a posição Base aplicada ao Quarto e à Sala e o Escritório desligado"> |
