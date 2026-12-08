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

## Se connecter à mon serveur (connexion par navigateur)

Au lieu de saisir un jeton à la main, chaque personne peut se connecter avec **le compte qu’elle a déjà sur votre serveur** (identifiant, mot de passe, double authentification). Dans **Passerelle IA**, elle indique l’adresse du serveur puis clique sur **Se connecter à mon serveur** : la page de connexion habituelle du serveur s’ouvre dans son navigateur, et le jeton revient tout seul dans PleyCompanion. Rien n’est installé sur le PC : seulement des échanges HTTPS, compatibles avec les proxys d’entreprise qui inspectent le trafic, tant que leur certificat est reconnu par Windows.

- Le mot de passe et le second facteur restent dans le navigateur : ils ne passent jamais par PleyCompanion.
- L’adresse de la passerelle et la session sont enregistrées ensemble, seulement si la connexion réussit. Les jetons sont chiffrés pour la session Windows (DPAPI) et ne sont jamais envoyés à une autre adresse que celle pour laquelle ils ont été obtenus.
- Le jeton d’accès remplace le jeton saisi à la main tant que la session existe. **Se déconnecter** révoque la session sur le serveur (s’il le propose), l’oublie sur le PC, et le jeton saisi à la main, s’il y en a un, s’applique de nouveau.
- Le jeton d’accès est renouvelé tout seul une minute avant son expiration, ou une fois après un refus `401` de la passerelle. Si le serveur n’accepte plus la session, la page affiche « Votre session a expiré » et propose de se reconnecter.

C’est le standard OAuth 2.0 pour les applications de bureau : n’importe quel serveur peut le proposer. Le contrat exact que PleyCompanion attend est ci-dessous.

### Contrat côté serveur

`{passerelle}` désigne l’adresse saisie dans PleyCompanion, par exemple `https://passerelle.exemple/pley`.

| Élément | Valeur attendue |
|---|---|
| Normes | OAuth 2.0 code d’autorisation (RFC 6749), PKCE `S256` obligatoire (RFC 7636), application native avec retour sur l’adresse de bouclage (RFC 8252), découverte (RFC 8414), révocation facultative (RFC 7009), paramètre `iss` facultatif (RFC 9207) |
| Client | public, `client_id` = `pleycompanion`, **sans secret** (`token_endpoint_auth_method` = `none`) |
| Portée | `scope` = `pley.gateway` |
| Adresse de retour | `http://127.0.0.1:{port}/callback`, le port change à chaque connexion : accepter tout port pour cette forme exacte (RFC 8252, section 7.3), refuser toute autre adresse |
| Adresses | `https://`, avec un certificat reconnu par Windows (`http://` simple seulement sur un réseau privé ou Tailscale) |

**1. Découverte.** `GET {passerelle}/.well-known/oauth-authorization-server` répond `200` en `application/json`, **sans exiger le jeton de la passerelle** :

```json
{
  "issuer": "https://passerelle.exemple/pley",
  "authorization_endpoint": "https://passerelle.exemple/connexion/autoriser",
  "token_endpoint": "https://passerelle.exemple/connexion/jeton",
  "revocation_endpoint": "https://passerelle.exemple/connexion/revoquer",
  "response_types_supported": ["code"],
  "grant_types_supported": ["authorization_code", "refresh_token"],
  "code_challenge_methods_supported": ["S256"],
  "token_endpoint_auth_methods_supported": ["none"],
  "scopes_supported": ["pley.gateway"],
  "authorization_response_iss_parameter_supported": true
}
```

Si cette adresse répond `404`, PleyCompanion essaie ensuite la forme de la RFC 8414 (`https://hôte/.well-known/oauth-authorization-server/pley`), puis la racine (`https://hôte/.well-known/oauth-authorization-server`). `revocation_endpoint` et `authorization_response_iss_parameter_supported` sont facultatifs. Si le serveur annonce les listes `response_types_supported`, `grant_types_supported` ou `code_challenge_methods_supported`, elles doivent contenir `code`, `authorization_code` et `S256`.

**2. Autorisation (dans le navigateur).** PleyCompanion ouvre :

```
{authorization_endpoint}?response_type=code&client_id=pleycompanion
  &redirect_uri=http%3A%2F%2F127.0.0.1%3A{port}%2Fcallback&scope=pley.gateway
  &state={aléatoire}&code_challenge={BASE64URL(SHA256(verifier))}&code_challenge_method=S256
```

Le serveur affiche sa propre page de connexion (mot de passe, double authentification), éventuellement une page de consentement, puis redirige vers `http://127.0.0.1:{port}/callback?code={code}&state={state}` (avec `&iss={issuer}` s’il l’annonce). En cas de refus : `?error=access_denied&state={state}`. Le code est à usage unique et de courte durée (une minute suffit).

**3. Jeton.** `POST {token_endpoint}` en `application/x-www-form-urlencoded`, sans jeton de passerelle :

```
grant_type=authorization_code&code={code}&redirect_uri={même adresse}&client_id=pleycompanion&code_verifier={verifier}
```

Le serveur vérifie le code, l’adresse de retour et `BASE64URL(SHA256(code_verifier)) == code_challenge`, puis répond :

```json
{ "access_token": "…", "token_type": "Bearer", "expires_in": 3600, "refresh_token": "…", "scope": "pley.gateway" }
```

Le jeton d’accès est fait de caractères ASCII visibles, 8 Kio au plus (il voyage dans un en-tête). `expires_in` est conseillé (une heure par exemple) ; une valeur hors d’une minute à un an est ignorée.

**4. Renouvellement.** `POST {token_endpoint}` avec `grant_type=refresh_token&refresh_token={…}&client_id=pleycompanion`. La rotation est conseillée : renvoyer un nouveau `refresh_token` et invalider l’ancien (PleyCompanion garde l’ancien si aucun n’est renvoyé). Une session révoquée, expirée ou un compte désactivé répond `400` avec `{"error":"invalid_grant"}` : PleyCompanion oublie la session et demande de se reconnecter. Toute autre erreur (`5xx`, réseau) est réessayée plus tard.

**5. Révocation (facultative).** À la déconnexion, `POST {revocation_endpoint}` avec `token={refresh_token}&token_type_hint=refresh_token&client_id=pleycompanion`. Répondre `200` même pour un jeton inconnu.

**6. Utilisation par la passerelle.** Chaque demande vers `{passerelle}/…` (fournisseurs d’IA, `pley-sante`) porte `X-Pley-Gateway-Token: {access_token}`. La passerelle vérifie le jeton (signature et expiration d’un JWT, ou introspection RFC 7662 auprès du serveur d’autorisation), la portée `pley.gateway` et que le compte est actif, retire l’en-tête, puis relaie. Jeton invalide ou expiré : `401`. Les adresses des étapes 1 à 5 ne doivent **pas** exiger ce jeton. Un jeton statique saisi à la main peut continuer d’être accepté à côté.

**7. Inscription (conseillée).** Le serveur peut considérer la première connexion réussie du client `pleycompanion` comme l’inscription de la personne : c’est seulement ensuite qu’une rubrique PleyCompanion apparaît pour elle dans l’application du serveur (voir et révoquer ses sessions, par exemple). Désactiver un compte ou révoquer ses sessions invalide les jetons de renouvellement.

Bonnes pratiques : jetons d’accès courts (une heure), rotation des jetons de renouvellement, limite de tentatives sur l’adresse de jeton, aucun jeton dans les journaux, et les clés des fournisseurs gardées sur le serveur (une clé par équipe ou par personne si besoin, choisie selon le compte du jeton).

### Exemple nginx avec vérification par le serveur d’autorisation

Avec la connexion par navigateur, remplacez dans l’exemple nginx ci-dessous la règle globale `if ($pley_autorise = 0) { return 401; }` par une vérification sur chaque `location` de fournisseur. Ici, un service local du serveur (`/verifier`, à écrire dans votre application) répond `204` pour un jeton valide et `401` sinon :

```nginx
location = /pley-verification {
    internal;
    proxy_pass http://127.0.0.1:8081/verifier;   # votre application, sur le serveur
    proxy_pass_request_body off;
    proxy_set_header Content-Length "";
    proxy_set_header X-Pley-Gateway-Token $http_x_pley_gateway_token;
}

location /pley/anthropic/ {
    auth_request /pley-verification;
    proxy_pass https://api.anthropic.com/;
    proxy_set_header Host api.anthropic.com;
    proxy_set_header X-Pley-Gateway-Token "";
}

# Découverte, autorisation, jeton et révocation : sans auth_request.
location = /pley/.well-known/oauth-authorization-server { proxy_pass http://127.0.0.1:8081/oauth/metadata; }
```

Faites relire ce choix par la personne qui gère la sécurité du serveur.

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
| « ne propose pas la connexion par navigateur » | Aucune adresse de découverte (étape 1 du contrat) : utilisez un jeton saisi à la main |
| « n’accepte pas encore PleyCompanion (invalid_client…) » | Client `pleycompanion` ou adresse de retour `http://127.0.0.1:{port}/callback` non déclarés sur le serveur |
| « Votre session a expiré » | Le serveur a répondu `invalid_grant` au renouvellement : reconnectez-vous |

Le journal de PleyCompanion indique seulement le mode choisi (« proxy de Windows, passerelle IA active »), jamais une adresse.
