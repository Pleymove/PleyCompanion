Régression de la bêta 7 (Draw & Explain) : la réponse qu'un modèle peut écrire à « explique-moi le moteur électrique avec une
animation » quand il oublie le langage de dessin. Ce n'est pas un programme : la scène ne doit rien en exécuter (DrawStageLesson.ProgramIn
ne lit que les blocs ```js), et l'application ne doit jamais l'afficher comme du code brut. Utilisé par le job CI drawstage-video.

```html
<!DOCTYPE html>
<html lang="fr">
<head><meta charset="utf-8"><title>Moteur électrique</title></head>
<body>
<canvas id="moteur" width="640" height="360"></canvas>
<script>
const ctx = document.getElementById('moteur').getContext('2d');
let angle = 0;
function frame() { ctx.clearRect(0, 0, 640, 360); ctx.save(); ctx.translate(320, 180); ctx.rotate(angle); ctx.fillRect(-80, -10, 160, 20); ctx.restore(); angle += 0.05; requestAnimationFrame(frame); }
frame();
</script>
</body>
</html>
```
