# Habit & Goal Tracker App - Single Docker Image
# Usage:
#   docker run -p 8080:8080 bykeny/habit-goal-tracker
#   (Uses in-memory database if DATABASE_URL not provided)
#
#   docker run -p 8080:8080 -e DATABASE_URL="Host=...;Port=5432;Database=...;Username=...;Password=..." bykeny/habit-goal-tracker
#   (Uses PostgreSQL with provided connection string or postgres:// URI)

# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files and restore dependencies
COPY HabitGoalTrackerApp.csproj ./
COPY Streakly.ServiceDefaults/Streakly.ServiceDefaults.csproj ./Streakly.ServiceDefaults/
RUN dotnet restore HabitGoalTrackerApp.csproj

# Copy the rest of the source and publish
COPY . .
RUN dotnet publish HabitGoalTrackerApp.csproj -c Release -o /app/publish --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

COPY --from=build /app/publish .

# Ensure upload directory exists and is writable by the non-root ASP.NET user
RUN mkdir -p /app/wwwroot/images/profiles \
    && chown -R $APP_UID:$APP_UID /app/wwwroot/images/profiles

# Configure ASP.NET Core
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

EXPOSE 8080

USER $APP_UID

ENTRYPOINT ["dotnet", "HabitGoalTrackerApp.dll"]
