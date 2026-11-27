# AdjointFM

Un adjoint pour Football Manager 27 qui suit le match avec toi, met la partie en pause aux
moments clés (changement adverse, match qui bascule) et explique où ça pêche, avec une
fiabilité qui dépend des vraies notes de ton adjoint dans le jeu.

- **Installer et tester** : [INSTALLATION.md](INSTALLATION.md)
- **Comment ça marche** : [CONCEPTION.md](CONCEPTION.md)

```bash
dotnet test                                         # tests
dotnet run --project src/AdjointFM.Simulateur       # un match commenté dans la console
dotnet run --project src/AdjointFM.Compagnon        # l'application (mode démo)
```
