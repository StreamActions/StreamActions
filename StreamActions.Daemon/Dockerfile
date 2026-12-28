#
# This file is part of StreamActions.
# Copyright © 2019-2026 StreamActions Team (streamactions.github.io)
#
# StreamActions is free software: you can redistribute it and/or modify
# it under the terms of the GNU Affero General Public License as published by
# the Free Software Foundation, either version 3 of the License, or
# (at your option) any later version.
#
# StreamActions is distributed in the hope that it will be useful,
# but WITHOUT ANY WARRANTY; without even the implied warranty of
# MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
# GNU Affero General Public License for more details.
#
# You should have received a copy of the GNU Affero General Public License
# along with StreamActions.  If not, see <https://www.gnu.org/licenses/>.
#

FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props StreamActions.sln LICENSE ./
COPY StreamActions.Common/StreamActions.Common.csproj StreamActions.Common/
COPY StreamActions.Abstractions/StreamActions.Abstractions.csproj StreamActions.Abstractions/
COPY StreamActions.Web.Abstractions/StreamActions.Web.Abstractions.csproj StreamActions.Web.Abstractions/
COPY StreamActions.Twitch/StreamActions.Twitch.csproj StreamActions.Twitch/
COPY StreamActions.YouTube/StreamActions.YouTube.csproj StreamActions.YouTube/
COPY StreamActions.Discord/StreamActions.Discord.csproj StreamActions.Discord/
COPY StreamActions.Integrations/StreamActions.Integrations.csproj StreamActions.Integrations/
COPY StreamActions.Core/StreamActions.Core.csproj StreamActions.Core/
COPY StreamActions.Database/StreamActions.Database.csproj StreamActions.Database/
COPY StreamActions.Scripting/StreamActions.Scripting.csproj StreamActions.Scripting/
COPY StreamActions.Twitch.UI/StreamActions.Twitch.UI.csproj StreamActions.Twitch.UI/
COPY StreamActions.YouTube.UI/StreamActions.YouTube.UI.csproj StreamActions.YouTube.UI/
COPY StreamActions.Discord.UI/StreamActions.Discord.UI.csproj StreamActions.Discord.UI/
COPY StreamActions.Integrations.UI/StreamActions.Integrations.UI.csproj StreamActions.Integrations.UI/
COPY StreamActions.Web/StreamActions.Web.csproj StreamActions.Web/
COPY StreamActions.Daemon/StreamActions.Daemon.csproj StreamActions.Daemon/

RUN dotnet restore StreamActions.Daemon/StreamActions.Daemon.csproj

COPY StreamActions.Common/ StreamActions.Common/
COPY StreamActions.Abstractions/ StreamActions.Abstractions/
COPY StreamActions.Web.Abstractions/ StreamActions.Web.Abstractions/
COPY StreamActions.Twitch/ StreamActions.Twitch/
COPY StreamActions.YouTube/ StreamActions.YouTube/
COPY StreamActions.Discord/ StreamActions.Discord/
COPY StreamActions.Integrations/ StreamActions.Integrations/
COPY StreamActions.Core/ StreamActions.Core/
COPY StreamActions.Database/ StreamActions.Database/
COPY StreamActions.Scripting/ StreamActions.Scripting/
COPY StreamActions.Twitch.UI/ StreamActions.Twitch.UI/
COPY StreamActions.YouTube.UI/ StreamActions.YouTube.UI/
COPY StreamActions.Discord.UI/ StreamActions.Discord.UI/
COPY StreamActions.Integrations.UI/ StreamActions.Integrations.UI/
COPY StreamActions.Web/ StreamActions.Web/
COPY StreamActions.Daemon/ StreamActions.Daemon/

RUN dotnet publish StreamActions.Daemon/StreamActions.Daemon.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:48d998547a4ababd526e52f9d11420393ca8671648025978813ec7f46feae8b4 AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends curl libstdc++6 \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /etc/streamactions /var/lib/streamactions/plugins /var/lib/streamactions/backups /var/log/streamactions \
    && chown -R $APP_UID:$APP_UID /etc/streamactions /var/lib/streamactions /var/log/streamactions

COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true

EXPOSE 8080

VOLUME ["/etc/streamactions", "/var/lib/streamactions", "/var/log/streamactions"]

USER $APP_UID

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
    CMD curl -fsS http://127.0.0.1:8080/healthz || exit 1

ENTRYPOINT ["dotnet", "StreamActions.Daemon.dll", "--config-dir=/etc/streamactions", "--data-dir=/var/lib/streamactions", "--log-dir=/var/log/streamactions", "--plugins-dir=/var/lib/streamactions/plugins", "--backup-dir=/var/lib/streamactions/backups"]

