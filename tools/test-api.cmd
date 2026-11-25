@echo off
rem Starts the API on the disposable test database ServiceDesk_Tests (port 5299). Never touches ServiceDesk.
cd /d "%~dp0.."
set ASPNETCORE_ENVIRONMENT=Development
set ASPNETCORE_URLS=http://localhost:5299
set "ConnectionStrings__Default=Server=.\SQLEXPRESS;Database=ServiceDesk_Tests;Trusted_Connection=True;TrustServerCertificate=True"
set Database__MigrateOnStartup=true
set Database__SeedOnStartup=true
set Seed__SampleData=true
set Seed__AdminPassword=Admin@12345
set RateLimiting__AuthPermitPerMinute=1000
set RateLimiting__SubmissionsPerMinute=1000
set RateLimiting__GlobalPermitPerMinute=100000
dotnet run --no-launch-profile --project src\ServiceDesk.Api
