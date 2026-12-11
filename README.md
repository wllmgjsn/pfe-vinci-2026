## Prérequis (IMPORTANT)
Avoir installé sur sa machine:
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js](https://nodejs.org/) (version LTS récente) et npm
- [Docker](https://www.docker.com/) avec Docker Compose (pour PostgreSQL et Mailpit)

## 1. Configurer l'environnement

À la racine du projet, copiez le fichier d'exemple :

```bash
cp .env.example .env
```

Puis remplacez `DB_PASSWORD` dans `.env` pour obtenir :

```env
DB_NAME=kineline
DB_USER=kineline
DB_PASSWORD=kineline
DB_PORT=5433
```

Ces valeurs doivent correspondre à celles dans :
[backend/appsettings.Development.json](backend/appsettings.Development.json).

## 2. Démarrer la base de données et Mailpit

À la racine du projet :

```bash
docker compose up -d
```

Cette commande démarre :

- PostgreSQL sur `localhost:5433` ;
- Mailpit, qui reçoit les e-mails envoyés par l'application (par exemple la réinitialisation
  du mot de passe). Vous pouvez les consulter sur <http://localhost:8025>.

## 3. Lancer le backend

```bash
cd backend
dotnet run
```

L'API écoute sur <http://localhost:5066>. Au premier démarrage, le backend crée les tables.

## 4. Lancer le frontend

Dans un autre terminal :

```bash
cd frontend
npm install
npm start
```

Ouvrez <http://localhost:4200>. Les appels à `/api` sont redirigés vers le backend par
[frontend/proxy.conf.json](frontend/proxy.conf.json) : le backend doit donc tourner sur le port 5066.

## Comptes de démonstration

Tous les comptes ont le mot de passe `azertyuiop`.

| Rôle | E-mail |
|---|---|
| Administrateur | `christophe.line@admin.kineline.be` |
| Étudiant | `selin.kavlak@student.kineline.be` |
| Client | `brigitte@mail.com` |

La liste complète se trouve dans la section `Seed:Users` de
[backend/appsettings.Development.json](backend/appsettings.Development.json).

## Repartir d'une base vide

Pour supprimer toutes les données et revenir aux données de démonstration :

```bash
docker compose down -v
docker compose up -d
```

Relancez ensuite le backend.