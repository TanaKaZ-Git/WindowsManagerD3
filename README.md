# WindowsManagerD3

Gestionnaire de fenêtres pour jouer à **DOFUS 3** en multicompte sous Windows 10 et 11.

![La barre flottante et la fenêtre de WindowsManagerD3](apercu.png)

> WindowsManagerD3 est un outil non officiel, sans lien avec Ankama. DOFUS et Ankama sont des marques d'Ankama.

## Fonctions

- Passer d'une fenêtre à l'autre au clavier ou depuis une barre flottante, même au choix du serveur ou du personnage
- Choisir l'ordre, le chef, deux équipes, et les personnages à ignorer
- Copier la commande d'invitation de tout le groupe, sans le chef
- Masquer le préfixe commun des pseudos et utiliser ses propres images de classes
- Trier la barre des tâches

## Installer

1. Télécharge `WindowsManagerD3.zip` depuis la page [Releases](https://github.com/TanaKaZ-Git/WindowsManagerD3/releases).
2. Décompresse-le dans un dossier à lui, pas directement dans « Téléchargements ».
3. Lance `WindowsManagerD3.exe`. Aucun droit administrateur n'est demandé.

Le programme n'est pas signé, donc SmartScreen peut afficher un avertissement. N'ajoute jamais d'exclusion à ton antivirus pour lui.

## Raccourcis d'origine

| Raccourci | Action |
|---|---|
| `Ctrl+Tab` / `Ctrl+Maj+Tab` | Personnage suivant / précédent |
| `Ctrl+F1` à `Ctrl+F8` | Personnage 1 à 8 |
| `Ctrl+F9` | Chef |
| `Ctrl+F10` | Copier l'invitation de groupe |
| `Ctrl+F11` | Changer d'équipe |
| `Ctrl+F12` | Montrer ou cacher WindowsManagerD3 |

Ils sont tous modifiables. Par défaut, ils ne sont actifs que dans DOFUS et dans WindowsManagerD3.

## Ce que WindowsManagerD3 ne fait pas

L'outil est conçu pour respecter les CGU d'Ankama :

- Il n'envoie aucune touche et aucun clic au jeu.
- Il ne touche à aucun fichier du jeu, ni en lecture ni en écriture.
- Il ne fait aucune capture d'écran et aucune reconnaissance d'image ou de texte (OCR).
- Il ne lit ni la mémoire ni le réseau du jeu.
- Il n'écoute pas le clavier : Windows lui signale seulement les raccourcis choisis.
- Il ne se connecte pas à Internet.

Pour reconnaître les personnages, il lit seulement le titre des fenêtres, celui que Windows affiche dans la barre des tâches. Une pression change une seule fenêtre. L'invitation de groupe est copiée dans le presse-papiers, et c'est au joueur de la coller.

## Règles du jeu

WindowsManagerD3 n'est ni validé ni autorisé officiellement par Ankama. Il est conçu pour respecter la règle donnée en mars 2026 par le [compte officiel de DOFUS Rétro](https://x.com/DOFUSRetro_FR/status/2031323028072681799) : un logiciel tiers est toléré uniquement s'il ne modifie pas le jeu ou ses fichiers et n'interagit pas avec eux. Ce message concerne DOFUS Rétro, et Ankama peut changer ses règles : tu utilises l'outil sous ta responsabilité.

N'utilise pas le multicompte sur les serveurs monocomptes. N'associe pas WindowsManagerD3 à une macro ou à un logiciel qui duplique les clics.

## Compiler

Double-clique sur `compiler.bat`. Il utilise le compilateur C# fourni avec Windows, sans rien installer.

Les fichiers de la page Releases sont compilés par GitHub à partir de ce code. Une version publiée n'est jamais remplacée : toute correction reçoit un nouveau numéro.

Chaque version a aussi une preuve d'origine, enregistrée dans un registre public séparé de la page Releases. Elle permet de vérifier que le fichier vient bien de ce code, avec [GitHub CLI](https://cli.github.com) :

```
gh attestation verify WindowsManagerD3.zip --repo TanaKaZ-Git/WindowsManagerD3
gh attestation verify WindowsManagerD3.exe --repo TanaKaZ-Git/WindowsManagerD3
```

## Licence

[MIT](LICENSE). Les pictogrammes de classes sont des dessins originaux. Merci de ne pas proposer d'images issues du jeu.
