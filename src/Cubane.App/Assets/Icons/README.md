# Icônes Cubane

Jeu initial de fichiers SVG originaux : `cubane.svg` pour la marque, `interface/` pour les fonctions de l’IDE et `files/` pour les types de fichiers. Les icônes utilisent un canevas de 24 × 24 (64 × 64 pour la marque) et un fond transparent, conçu pour une interface sombre. Elles peuvent être redimensionnées sans perte.

`files/manifest.json` associe les extensions aux icônes ; effectuer la comparaison sans distinction de casse et utiliser `generic.svg` en l’absence de correspondance. Les SVG comportent du texte : leur rendu dépend des polices disponibles. Tester les tailles réelles et convertir les glyphes en tracés si une fidélité identique est nécessaire sur toutes les plateformes.

Ces fichiers sont des ressources graphiques autonomes ; leur chargement et leur association à l’interface Avalonia restent à implémenter. Pour ajouter un type, créer un SVG dans `files/` puis ajouter son nom et ses extensions au manifeste. Ne pas attribuer une extension à plusieurs entrées.
