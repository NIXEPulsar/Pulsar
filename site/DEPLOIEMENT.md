# Mise en ligne du site PULSAR (Cloudflare Pages + D1 + Stripe)

Rien de ce qui suit n'est simulé : tant que ces étapes ne sont pas faites, le site affiche « boutique non configurée » et l'application reste en version Démo.
**Ne vendez pas avant d'être déclaré comme vendeur** (statut, SIRET, TVA le cas échéant) et d'avoir fait relire les textes légaux.

## 1. Comptes à créer
- Cloudflare (gratuit suffit pour démarrer), Stripe (compte activé pour encaisser), Resend (e-mails, optionnel mais recommandé), un nom de domaine.

## 2. Base de données D1
```
cd site && npm install
npx wrangler login
npx wrangler d1 create pulsar          # copier le database_id dans wrangler.toml
npx wrangler d1 migrations apply pulsar --remote
```

## 3. Projet Pages
```
npm run build                          # régénère public/ depuis pages/ et site.config.json
npx wrangler pages project create pulsar --production-branch main
npm run deploy
```
Dans Cloudflare : Pages > pulsar > Settings > Functions > D1 bindings : variable `DB` = base `pulsar`.
Variables (wrangler.toml ou tableau de bord) : `SITE_URL` (https://votre-domaine), `MAIL_FROM`, `STRIPE_AUTOMATIC_TAX` (1 si Stripe Tax est actif).

## 4. Clés et secrets
```
npm run keys
```
Affiche `LICENSE_SIGNING_KEY`, `LICENSE_PEPPER`, `LICENSE_ENC_KEY`, `ADMIN_TOKEN` et la **clé publique**. Enregistrez chaque secret :
```
npx wrangler pages secret put LICENSE_SIGNING_KEY --project-name pulsar
(idem LICENSE_PEPPER, LICENSE_ENC_KEY, ADMIN_TOKEN, STRIPE_SECRET_KEY, STRIPE_PRICE_ID, STRIPE_WEBHOOK_SECRET, RESEND_API_KEY)
```
Conservez ces valeurs dans un gestionnaire de mots de passe. Perdre `LICENSE_PEPPER` ou `LICENSE_SIGNING_KEY` rend les licences existantes invérifiables.

## 5. Stripe
1. Produit « PULSAR Premium », prix unique 12,99 € (paiement unique) : copier l'identifiant du prix dans `STRIPE_PRICE_ID`. Le prix affiché sur le site (`price` dans `site.config.json`) doit être identique.
2. Webhook : URL `https://votre-domaine/api/webhook/stripe`, événements `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `charge.refunded`, `charge.dispute.created`. Copier le secret de signature dans `STRIPE_WEBHOOK_SECRET`.
3. Tester d'abord en mode test avec une carte de test, puis passer en mode live.

## 6. Domaine et e-mails
Ajouter le domaine personnalisé dans Pages, puis vérifier le domaine d'envoi dans Resend (SPF/DKIM) pour `MAIL_FROM`.

## 7. Textes légaux
Remplir `site.config.json` (vendeur, hébergeur, médiateur, délai de support), relancer `npm run build` et vérifier qu'aucun « [À compléter] » ne subsiste. Les textes (mentions, confidentialité, CGV) sont des modèles : faites-les relire par un professionnel du droit.

## 8. Hébergement du fichier de téléchargement (automatique avec RELEASES_REPO)
Si la variable `RELEASES_REPO` (wrangler.toml) pointe vers le dépôt public de téléchargement, le site lit tout seul la dernière version (numéro, taille, SHA-256, lien) : plus rien à saisir dans /admin. Une version saisie dans /admin garde la priorité.

Le dépôt GitHub est privé : le lien de la release n'est pas public. Hébergez Pulsar.exe / PulsarSetup.exe à une adresse publique (Cloudflare R2 avec domaine public, ou dépôt public de releases), puis publiez la version dans `/admin` > Publier une version, **deux fois** : « Démo » (page Télécharger, publique) et « Premium » (lien affiché seulement après l'achat, sur la page Merci et Mes licences). Le fichier Premium reste verrouillé sans licence activée. La CI affiche les lignes à recopier (lien, taille, SHA-256) dans le résumé du build quand le dépôt public est configuré (secret `RELEASES_TOKEN`, variable `PULSAR_RELEASES_REPO`). Pensez à relancer `deployer.ps1` (ou `wrangler d1 migrations apply pulsar --remote`) pour appliquer la migration 0002. `/api/download` redirige vers cette adresse ; sans version publiée, il renvoie 404 (aucun faux lien).

## 9. Application
Dans GitHub > Settings > Secrets and variables > Actions > Variables : `PULSAR_SITE_URL` (adresse du site) et `PULSAR_LICENSE_PUBKEY` (clé publique de l'étape 4). Le prochain build produit une application reliée à la boutique. Sans ces variables : Démo seule.

## 10. Administration
`https://votre-domaine/admin`, connexion avec `ADMIN_TOKEN`. Conseil : protéger aussi `/admin*` par Cloudflare Access.

## Mise en ligne sans PC (depuis le téléphone)
Le workflow GitHub « Déployer le site » fait la même chose que `deployer.ps1` : tests, migrations de la base, génération et mise en ligne. Il se lance seul à chaque changement du dossier `site/`, ou à la main (onglet Actions, « Déployer le site », « Run workflow »). Il faut une seule fois trois secrets GitHub (Settings, Secrets and variables, Actions) :
- `CLOUDFLARE_API_TOKEN` : jeton créé dans Cloudflare (My Profile, API Tokens, Create Token, Custom token) avec deux permissions de compte : **Cloudflare Pages : Edit** et **D1 : Edit**.
- `CLOUDFLARE_ACCOUNT_ID` : identifiant du compte (visible dans l'adresse du tableau de bord Cloudflare, ou à droite de la page Workers et Pages).
- `D1_DATABASE_ID` : identifiant de la base D1 `pulsar` (Cloudflare, Storage et bases de données, D1, pulsar). C'est la valeur de `database_id` de votre `wrangler.toml` local.
Les secrets de l'application (clés Stripe, licence, etc.) restent dans Cloudflare : le déploiement ne les touche pas.

## Remarques
- Windows SmartScreen peut avertir tant que l'exécutable n'est pas signé (certificat de signature de code recommandé avant la vente).
- Tests du site : `npm test` (aucun service externe requis).
