#
# This file is part of StreamActions.
# Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src

COPY .editorconfig Directory.Build.props Directory.Packages.props StreamActions.sln LICENSE ./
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
    --no-restore \
    && mkdir -p /staging/etc/streamactions /staging/var/lib/streamactions/plugins /staging/var/lib/streamactions/backups /staging/var/log/streamactions

FROM mcr.microsoft.com/dotnet/aspnet:10.0-resolute-chiseled-extra AS runtime
LABEL org.opencontainers.image.licenses="AGPL-3.0-or-later"
WORKDIR /app

COPY --from=build --chown=$APP_UID:$APP_UID /staging/etc/streamactions /etc/streamactions
COPY --from=build --chown=$APP_UID:$APP_UID /staging/var/lib/streamactions /var/lib/streamactions
COPY --from=build --chown=$APP_UID:$APP_UID /staging/var/log/streamactions /var/log/streamactions
COPY --from=build /app/publish .
COPY --from=build /src/LICENSE /app/LICENSE

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true

EXPOSE 8080

VOLUME ["/etc/streamactions", "/var/lib/streamactions", "/var/log/streamactions"]

USER $APP_UID

HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD ["dotnet", "/app/StreamActions.Daemon.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "StreamActions.Daemon.dll", "--config-dir=/etc/streamactions", "--data-dir=/var/lib/streamactions", "--log-dir=/var/log/streamactions", "--plugins-dir=/var/lib/streamactions/plugins", "--backup-dir=/var/lib/streamactions/backups"]

