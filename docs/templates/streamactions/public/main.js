/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
 *
 * StreamActions is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * StreamActions is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with StreamActions.  If not, see <https://www.gnu.org/licenses/>.
 */

function isCanaryBuild() {
  const channelMeta = document.querySelector('meta[name="streamactions:doc-channel"]');
  if (channelMeta && channelMeta.getAttribute('content') === 'canary') {
    return true;
  }

  return window.location.pathname === '/canary' || window.location.pathname.startsWith('/canary/');
}

function buildEquivalentUrl(targetChannel) {
  const { pathname, search, hash } = window.location;
  const onCanary = pathname === '/canary' || pathname.startsWith('/canary/');

  if (targetChannel === 'canary') {
    const nextPath = onCanary ? pathname : `/canary${pathname.startsWith('/') ? pathname : `/${pathname}`}`;
    return `${nextPath}${search}${hash}`;
  }

  const strippedPath = onCanary ? (pathname.replace(/^\/canary(?=\/|$)/, '') || '/') : pathname;
  return `${strippedPath}${search}${hash}`;
}

function renderVersionSwitcher() {
  if (document.querySelector('.sa-version-switcher')) {
    return;
  }

  const headerNav = document.querySelector('header .navbar-nav, header nav .collapse .navbar-nav, header nav');
  if (!headerNav) {
    return;
  }

  const container = document.createElement('div');
  container.className = 'sa-version-switcher';

  const label = document.createElement('label');
  label.className = 'sa-version-label';
  label.htmlFor = 'sa-doc-channel-select';
  label.textContent = 'Version';

  const select = document.createElement('select');
  select.id = 'sa-doc-channel-select';
  select.className = 'sa-version-select';
  select.setAttribute('aria-label', 'Documentation version');

  const releaseOption = document.createElement('option');
  releaseOption.value = 'release';
  releaseOption.textContent = 'Latest Release';

  const canaryOption = document.createElement('option');
  canaryOption.value = 'canary';
  canaryOption.textContent = 'Canary (main)';

  select.appendChild(releaseOption);
  select.appendChild(canaryOption);
  select.value = isCanaryBuild() ? 'canary' : 'release';

  select.addEventListener('change', () => {
    window.location.assign(buildEquivalentUrl(select.value));
  });

  container.appendChild(label);
  container.appendChild(select);
  headerNav.appendChild(container);
}

function renderCanaryBanner() {
  if (!isCanaryBuild() || document.querySelector('.sa-canary-banner')) {
    return;
  }

  const banner = document.createElement('div');
  banner.className = 'sa-canary-banner';
  banner.setAttribute('role', 'note');

  const text = document.createElement('span');
  const em = document.createElement('em');
  em.textContent = 'Unreleased ';
  const code = document.createElement('code');
  code.textContent = 'main';
  const tail = document.createElement('em');
  tail.textContent = ' branch documentation';
  text.appendChild(em);
  text.appendChild(code);
  text.appendChild(tail);

  const link = document.createElement('a');
  link.href = buildEquivalentUrl('release');
  link.className = 'sa-canary-link';
  link.textContent = 'Switch to Latest Release';

  banner.appendChild(text);
  banner.appendChild(link);

  const main = document.querySelector('main');
  if (main && main.parentNode) {
    main.parentNode.insertBefore(banner, main);
  } else {
    document.body.prepend(banner);
  }
}

export default {
  start: () => {
    renderCanaryBanner();
    renderVersionSwitcher();
  }
};
