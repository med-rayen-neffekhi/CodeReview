# Use the official .NET SDK image to build the application
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy the project file and restore dependencies
COPY ["AICodeReviewerAgent.csproj", "."]
RUN dotnet restore "AICodeReviewerAgent.csproj"

# Copy the rest of the source code
COPY . .

# Build the application
RUN dotnet build "AICodeReviewerAgent.csproj" -c Release -o /app/build

# Publish the application
FROM build AS publish
RUN dotnet publish "AICodeReviewerAgent.csproj" -c Release -o /app/publish

# Use the official ASP.NET Core runtime image
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
COPY --from=publish /app/publish .

# Set the ASP.NET Core URLs to listen on port 80 for all interfaces
ENV ASPNETCORE_URLS=http://+:80

# Expose the port the app runs on
EXPOSE 80

# Set the entry point
ENTRYPOINT ["dotnet", "AICodeReviewerAgent.dll"]