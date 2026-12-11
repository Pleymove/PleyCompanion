# Réseau d’entreprise : passerelle IA et proxy

Sur un PC d’entreprise, le proxy ou le pare-feu de la DSI bloque souvent les appels vers Claude, OpenAI et les autres fournisseurs d’IA en ligne. PleyCompanion propose deux réglages facultatifs, vides par défaut, dans **Paramètres › Fournisseurs IA › Fournisseurs avancés** :

- **Passerelle IA** : les demandes destinées aux fournisseurs d’IA en ligne partent vers votre propre serveur, qui les relaie. Ce serveur peut garder les clés API : elles ne sont alors plus sur le PC.
- **Proxy** : le proxy de Windows (comportement habituel), aucun proxy, ou un proxy personnalisé avec identifiant facultatif et option « Utiliser ma session Windows » (NTLM, Kerberos).

La dictée et la voix locales (Voxtral, Parakeet, Estelle et les autres modèles sur le PC) n’utilisent jamais le réseau : elles ne sont pas concernées.

## Ce qui passe par où

| Demande | Passerelle IA | Proxy |
|---|---|---|
| Claude (`api.anthropic.com`), OpenAI (`api.openai.com`, y compris la voix temps réel), Gemini, OpenRouter, Groq, Mistral, xAI | Oui, si une passerelle est réglée | Non : la passerelle est jointe directement |
| Téléchargement des modèles vocaux, catalogue, mises à jour de PleyCompanion | Non | Oui |
| Ollama, LM Studio, « Votre serveur compatible OpenAI » | Non (adresse déjà choisie par vous) | Oui, sauf adresse locale |
| Abonnement ChatGPT par Codex | Non : Codex est un programme séparé qui suit ses propres réglages réseau | Non |

Avec une passerelle réglée à `https://passerelle.exemple/pley`, une demande devient :

```
https://api.anthropic.com/v1/messages      →  https://passerelle.exemple/pley/anthropic/v1/messages
https://api.openai.com/v1/chat/completions →  https://passerelle.exemple/pley/openai/v1/chat/completions
wss://api.openai.com/v1/realtime?…         →  wss://passerelle.exemple/pley/openai/v1/realtime?…
```

Préfixes : `anthropic`, `openai`, `gemini` (`generativelanguage.googleapis.com`), `openrouter`, `groq`, `mistral`, `xai`.

Le jeton d’accès facultatif est envoyé dans l’en-tête `X-Pley-Gateway-Token`, uniquement à la passerelle. Il est chiffré sur le PC pour votre session Windows (DPAPI), comme le mot de passe du proxy. Aucune adresse, aucun identifiant et aucun secret n’est écrit dans les journaux.

Sécurité : l’adresse doit être en `https://`. Le `http://` simple n’est accepté que pour une adresse qui ne traverse pas Internet en clair : ce PC, un réseau privé (10.x, 172.16 à 31.x, 192.168.x), Tailscale (100.64.0.0/10, `*.ts.net`) ou un réseau IPv6 privé.

## Puissance nécessaire côté serveur

Très faible. Le serveur relaie seulement des requêtes HTTPS : le calcul de l’IA reste chez le fournisseur. Une petite machine virtuelle (1 vCPU, 512 Mo de RAM) suffit largement pour quelques utilisateurs. Les réponses en continu gardent une connexion ouverte pendant la réponse, ce que nginx gère sans effort.

## Mise en place avec nginx (recommandée)

Exemple générique, à adapter. Remplacez `passerelle.exemple`, les certificats et le jeton par les vôtres. Ne publiez jamais ce fichier une fois rempli.

```nginx
# /etc/nginx/conf.d/pley-passerelle.conf

# Le jeton attendu dans X-Pley-Gateway-Token (une longue valeur aléatoire : openssl rand -hex 32).
map $http_x_pley_gateway_token $pley_autorise {
    default                           0;
    "REMPLACEZ-PAR-VOTRE-JETON-LONG"  1;
}

# Voix temps réel d'OpenAI (websocket).
map $http_upgrade $pley_connexion {
    default upgrade;
    ''      close;
}

server {
    listen 443 ssl;
    server_name passerelle.exemple;
    ssl_certificate     /etc/ssl/passerelle/fullchain.pem;
    ssl_certificate_key /etc/ssl/passerelle/privkey.pem;

    client_max_body_size 30m;   # questions avec captures d'écran, audio
    proxy_read_timeout   300s;  # réponses longues
    proxy_buffering      off;   # réponses en continu (streaming)
    proxy_http_version   1.1;
    proxy_ssl_server_name on;

    if ($pley_autorise = 0) { return 401; }

    # Bouton « Tester » de PleyCompanion.
    location = /pley/pley-sante { default_type text/plain; return 200 "ok\n"; }

    location /pley/anthropic/ {
        proxy_pass https://api.anthropic.com/;
        proxy_set_header Host api.anthropic.com;
        proxy_set_header X-Pley-Gateway-Token "";
        # Clé gardée sur le serveur (facultatif) : décommentez.
        # proxy_set_header x-api-key "sk-ant-...";
    }

    location /pley/openai/ {
        proxy_pass https://api.openai.com/;
        proxy_set_header Host api.openai.com;
        proxy_set_header X-Pley-Gateway-Token "";
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection $pley_connexion;
        # proxy_set_header Authorization "Bearer sk-...";
    }

    location /pley/gemini/ {
        proxy_pass https://generativelanguage.googleapis.com/;
        proxy_set_header Host generativelanguage.googleapis.com;
        proxy_set_header X-Pley-Gateway-Token "";
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection $pley_connexion;
        # proxy_set_header x-goog-api-key "AIza...";
    }

    # Même modèle pour les autres, si vous les utilisez :
    # /pley/openrouter/ → https://openrouter.ai/    /pley/groq/ → https://api.groq.com/
    # /pley/mistral/    → https://api.mistral.ai/   /pley/xai/  → https://api.x.ai/
}
```

Puis `nginx -t && systemctl reload nginx`.

Sur le PC, dans PleyCompanion :

1. **Fournisseurs avancés › Passerelle IA** : adresse `https://passerelle.exemple/pley`, jeton, **Activer**, puis **Tester**. « La passerelle répond et accepte ce PC » confirme le lien.
2. **Vos fournisseurs** : ajoutez la clé du fournisseur comme d’habitude, puis **Tester**. La demande passe par la passerelle.
3. **Clé gardée sur le serveur** : si le serveur ajoute lui-même la clé (lignes `proxy_set_header` décommentées), saisissez dans le champ de clé du PC une valeur quelconque, par exemple `cle-sur-la-passerelle`. Le serveur la remplace ; la vraie clé ne quitte jamais le serveur.

## Lien entre le PC et le serveur

- **Réseau interne de l’entreprise** : si le PC joint déjà le serveur, rien à ajouter. Ajoutez l’hôte du serveur aux exceptions du proxy de Windows si la DSI le demande ; PleyCompanion joint de toute façon la passerelle sans proxy.
- **Tailscale** : installez Tailscale sur le PC et le serveur. La passerelle peut alors écouter sur l’adresse Tailscale du serveur (`listen 100.x.y.z:8080;`) et s’utiliser en `http://100.x.y.z:8080/pley` : le tunnel est déjà chiffré.
- **WireGuard** : même principe, avec l’adresse privée du tunnel (par exemple `http://10.8.0.1:8080/pley`).

Dans tous les cas, faites valider le choix par la DSI : c’est elle qui décide de ce qui peut sortir du réseau.

## Variante : un proxy sur le serveur (Squid)

Si la DSI préfère que **toutes** les sorties de PleyCompanion passent par le serveur (y compris les téléchargements de modèles et les mises à jour), installez un proxy comme Squid sur le serveur et choisissez **Proxy › Personnalisé** sur le PC, par exemple `http://100.x.y.z:3128`. Les clés restent alors sur le PC (le proxy ne voit que des connexions chiffrées). Les deux réglages peuvent se combiner : passerelle pour l’IA, proxy pour le reste.

## Variante : LiteLLM

[LiteLLM](https://github.com/BerriAI/litellm) peut servir de passerelle compatible OpenAI, avec ses propres clés virtuelles et limites de dépense. Dans PleyCompanion, déclarez-le dans **Fournisseurs avancés › Votre serveur compatible OpenAI**. Cette voie couvre les réponses, mais pas les fonctions qui parlent directement à l’API Claude ou à la voix temps réel d’OpenAI : pour celles-ci, préférez nginx ci-dessus.

## Dépannage

| Message | Cause probable |
|---|---|
| « Impossible de joindre la passerelle » | Adresse, tunnel ou pare-feu du serveur |
| « refuse le jeton d’accès » | Jeton différent entre le PC et `map` de nginx |
| « n’a pas d’adresse /pley-sante » | Bloc `location = …/pley-sante` absent : sans gravité, testez un fournisseur |
| « Le proxy demande un identifiant » | Proxy d’entreprise authentifié : activez « Utiliser ma session Windows » ou renseignez l’identifiant |
| « certificat https … pas reconnu » | Certificat auto-signé : utilisez un certificat reconnu par Windows, ou Tailscale en `http://` |

Le journal de PleyCompanion indique seulement le mode choisi (« proxy de Windows, passerelle IA active »), jamais une adresse.
