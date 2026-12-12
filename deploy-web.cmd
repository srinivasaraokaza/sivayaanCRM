@echo off
rem Uploads the built UI (deploy\web, made by build.ps1) to Cloudflare Pages with Wrangler.
rem First run opens a browser to sign in to Cloudflare. Usage: deploy-web.cmd [pages-project-name]
rem If the browser sign-in times out, use an API token instead: in Cloudflare create a token with
rem "Account > Cloudflare Pages > Edit", then in the same terminal set CLOUDFLARE_API_TOKEN and
rem CLOUDFLARE_ACCOUNT_ID before running this script (and pass the project name).
cd /d "%~dp0"
if not exist deploy\web\index.html (
  echo deploy\web is missing - run build.ps1 first.
  exit /b 1
)
if "%~1"=="" (
  rem Without a name Wrangler lists your Pages projects and lets you pick one or create a new one.
  call npx --yes wrangler pages deploy deploy\web --commit-dirty=true
) else (
  call npx --yes wrangler pages deploy deploy\web --project-name "%~1" --commit-dirty=true
)
