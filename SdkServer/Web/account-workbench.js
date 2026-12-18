const ACCOUNT_TEXT = {
  presets: ['预设与模块', 'Presets & modules'], characters: ['角色与编队', 'Characters & lineups'],
  inventory: ['仓库与皮肤', 'Inventory & skins'], progress: ['进度与引导', 'Progress & guides'],
  wallet: ['货币与高级属性', 'Currencies & attributes'], back: ['返回账号列表', 'Back to accounts'],
  online: ['在线', 'Online'], offline: ['离线', 'Offline'], disconnect: ['断开连接', 'Disconnect'],
  backup: ['手动备份', 'Create backup'], backups: ['存档快照', 'Snapshots'], restore: ['还原', 'Restore'],
  fresh_start: ['完全开荒', 'Fresh start'], fresh_start_info: ['清空进度、引导和仓库，回到 1 级与初始编队。', 'Reset progress, guides and inventory, and return to level 1 with the starter lineup.'],
  story_replay: ['仅重打主线', 'Replay the main story'], story_replay_info: ['清除主线关卡进度与章节星级奖励记录。', 'Reset main story clears and chapter star reward claims.'],
  clean_bag_keep_currency: ['清空仓库保留货币', 'Clear inventory and keep currencies'], clean_bag_keep_currency_info: ['清理仓库，保留角色所需的武器和默认皮肤。', 'Clear inventory while keeping weapons and default skins required by characters.'],
  full_sandbox: ['恢复满配沙盒', 'Restore sandbox setup'], full_sandbox_info: ['解锁关卡和引导，补全角色、仓库、货币、宿舍和图鉴。', 'Complete levels and guides, fill the roster and inventory, and restore currencies, dorm and gallery.'],
  levels: ['关卡进度', 'Level progress'], guides: ['引导与序章', 'Guides & prologue'],
  player_level: ['玩家等级与体力', 'Player level & stamina'], currencies: ['货币', 'Currencies'], misc: ['其他进度', 'Other progress'],
  items: ['消耗品与材料', 'Consumables & materials'], supplies: ['消耗品与材料', 'Consumables & materials'],
  weapons: ['武器', 'Weapons'], supports: ['后勤', 'Logistics'], skins: ['皮肤', 'Skins'],
  achievements: ['成就', 'Achievements'], gacha: ['抽卡', 'Gacha'], shop: ['商城', 'Shop'],
  riki: ['图鉴', 'Gallery'], dorm: ['宿舍', 'Dorm'], all: ['全部', 'All'], chapter: ['主线', 'Main story'],
  dlc: ['DLC', 'DLC'], daily: ['日常', 'Daily'], role: ['个人故事', 'Personal stories'], guide: ['引导', 'Guides'],
  vircapture: ['新星开拓', 'VirCapture'], vircapture_level: ['新星开拓等级', 'VirCapture level'], vircapture_exp: ['新星开拓经验', 'VirCapture EXP'],
  prologue: ['序章', 'Prologue'], beginner: ['新老手选择', 'Beginner classification'],
  zero: ['清零', 'Reset'], keep: ['保持', 'Keep'], full: ['全开', 'Fill'], maxOut: ['角色养成拉满', 'Max character progression'],
  module: ['模块', 'Module'], mode: ['操作', 'Action'], scope: ['范围与选项', 'Scope & options'],
  applySelected: ['应用所选变更', 'Apply selected changes'], apply: ['应用', 'Apply'], save: ['保存', 'Save'], remove: ['删除', 'Delete'], add: ['新增', 'Add'],
  addCharacter: ['添加角色', 'Add character'], addItem: ['新增物品', 'Add item'], noRows: ['没有记录', 'No records'],
  name: ['名称', 'Name'], level: ['等级', 'Level'], exp: ['经验', 'EXP'], vigor: ['体力', 'Stamina'],
  signature: ['签名', 'Signature'], break: ['突破', 'Ascension'], evolue: ['天启 / 精炼', 'Manifestation / Refinement'],
  proLevel: ['专精', 'Proficiency'], trust: ['好感', 'Trust'], skinId: ['皮肤 ID', 'Skin ID'], weaponUniqueId: ['武器 ID', 'Weapon ID'],
  count: ['数量', 'Quantity'], locked: ['锁定', 'Locked'], amount: ['余额', 'Balance'], attrs: ['原始属性', 'Raw attributes'],
  value: ['数值', 'Value'], strings: ['字符串属性', 'String attributes'], search: ['搜索名称或 ID', 'Search by name or ID'],
  stars: ['星级位', 'Star flags'], passes: ['通关数', 'Clears'], fullStars: ['满星通关', 'Full-star clear'],
  previous: ['上一页', 'Previous'], next: ['下一页', 'Next'], preserve: ['保留货币', 'Keep currencies'],
  preserveIds: ['保留的货币 ID，以逗号分隔', 'Currency IDs to keep, comma-separated'], force: ['强制下线并继续', 'Disconnect player and continue'],
  confirm: ['确认', 'Confirm'], cancel: ['取消', 'Cancel'], done: ['已保存', 'Saved'],
  deleteItem: ['删除物品？关联装备槽会自动解除或换为默认装备。', 'Delete this item? Its equipment slots will be cleared or repaired with default gear.'],
  deleteCharacter: ['删除角色及其编队引用？', 'Delete this character and remove it from lineups?'],
  affix1: ['词条 1', 'Affix 1'], affix2: ['词条 2', 'Affix 2'], affix3: ['词条 3', 'Affix 3'],
  none: ['无', 'None'], weaponPrefix: ['武器', 'Weapon'], skinPrefix: ['皮肤', 'Skin'], supportPrefix: ['后勤', 'Logistics']
};

function accountText(key) {
  return ACCOUNT_TEXT[key] ? t('workbench.' + key) : key;
}

function installAccountWorkbenchStrings() {
  for (const [key, [zh, en]] of Object.entries(ACCOUNT_TEXT)) {
    STRINGS.zh_CN['workbench.' + key] = zh;
    STRINGS.zh_TW['workbench.' + key] = zh;
    STRINGS.en_US['workbench.' + key] = en;
  }
}

async function renderAccountWorkbench(uid, tab) {
  setActiveTab('accounts');
  const tabs = ['presets', 'characters', 'inventory', 'progress', 'wallet'];
  if (!tabs.includes(tab)) tab = 'presets';
  const root = '/accounts/' + uid;
  const hash = location.hash;
  const profile = await api(root + '/state');
  if (location.hash !== hash) return;
  view.innerHTML = `<section class="account-workbench">
    <a class="link" href="#/accounts">← ${esc(accountText('back'))}</a>
    <div class="account-heading">
      <h2>${esc(profile.username)} <span class="muted">UID ${esc(uid)}</span></h2>
      <span class="pill ${profile.online ? 'good' : ''}"> ${esc(accountText(profile.online ? 'online' : 'offline'))} </span>
      <button data-disconnect class="ghost" ${profile.online ? '' : 'disabled'}>${esc(accountText('disconnect'))}</button>
      <button data-backup class="ghost" ${profile.initialized ? '' : 'disabled'}>${esc(accountText('backup'))}</button>
    </div>
    <nav class="account-tabs" aria-label="${esc(accountText('back'))}">${tabs.map(key =>
      `<a class="${tab === key ? 'active' : ''}" href="#/accounts/${uid}/${key}">${esc(accountText(key))}</a>`).join('')}</nav>
    <section class="account-content"></section>
    <dialog class="account-dialog"></dialog>
  </section>`;
  const workbench = view.querySelector('.account-workbench');
  const content = workbench.querySelector('.account-content');
  const formValues = form => Object.fromEntries(new FormData(form));
  const get = suffix => api(root + suffix);
  const text = key => esc(accountText(key));
  const button = (key, attrs = '') => `<button type="button" ${attrs}>${text(key)}</button>`;
  const options = (keys, selected) => keys.map(key => `<option value="${esc(key)}" ${key === selected ? 'selected' : ''}>${text(key)}</option>`).join('');
  const number = (key, value, attrs = '') => `<input name="${key}" type="number" min="0" step="1" ${attrs} value="${esc(value ?? '')}" aria-label="${text(key)}">`;
  const namedNumber = (key, value, attrs) => `<label>${text(key)} ${number(key, value, attrs)}</label>`;
  const table = (head, rows) => `<div class="account-table"><table><thead><tr>${head.map(key => `<th>${text(key)}</th>`).join('')}</tr></thead>
    <tbody>${rows || `<tr><td colspan="${head.length}">${text('noRows')}</td></tr>`}</tbody></table></div>`;
  const reload = () => location.hash === hash && renderAccountWorkbench(uid, tab);

  function confirmWrite(message, { preserve = false, force = false } = {}) {
    const dialog = workbench.querySelector('dialog');
    dialog.innerHTML = `<form method="dialog"><p>${esc(message)}</p>
      ${preserve ? `<label><input type="checkbox" name="keep"> ${text('preserve')}</label>` : ''}
      ${force ? `<label><input type="checkbox" name="force" required> ${text('force')}</label>` : ''}
      <div class="toolbar"><button value="no" formnovalidate class="ghost">${text('cancel')}</button><button value="yes">${text('confirm')}</button></div>
    </form>`;
    return new Promise(resolve => {
      dialog.returnValue = '';
      dialog.addEventListener('close', () => resolve(dialog.returnValue !== 'yes' ? null : {
        keep_currencies: !!dialog.querySelector('[name=keep]:checked'),
        force_disconnect: !!dialog.querySelector('[name=force]:checked')
      }), { once: true });
      dialog.showModal();
    });
  }

  let pending = false;
  async function write(path, method, body = {}, message, preserve = false, after = reload) {
    if (pending) return;
    pending = true;
    try {
      if (message) {
        const confirmation = await confirmWrite(message, { preserve, force: profile.online && path !== '/disconnect' });
        if (!confirmation) return;
        Object.assign(body, confirmation);
      }
      try { await api(root + path, { method, body }); }
      catch (error) {
        if (error.body?.code !== 'account_online') throw error;
        const confirmation = await confirmWrite(accountText('online'), { force: true });
        if (!confirmation) return;
        await api(root + path, { method, body: { ...body, force_disconnect: true } });
      }
      toast(accountText('done'));
      await after();
    } catch (error) { reportError(error); }
    finally { pending = false; }
  }

  workbench.querySelector('[data-disconnect]').onclick = () => write('/disconnect', 'POST', {}, accountText('disconnect') + '?');
  workbench.querySelector('[data-backup]').onclick = () => write('/backups', 'POST');

  function onClick(selector, fn) {
    content.querySelectorAll(selector).forEach(el => el.onclick = () => fn(el));
  }
  function onSubmit(selector, fn) {
    content.querySelectorAll(selector).forEach(form => form.onsubmit = event => {
      event.preventDefault();
      Promise.resolve(fn(form, formValues(form))).catch(reportError);
    });
  }

  function catalogForm(label, extra = '') {
    return `<form data-catalog class="toolbar"><input type="search" name="q" placeholder="${text('search')}" aria-label="${text('search')}">
      <button type="button" data-search>${text('search')}</button><select name="template_id" aria-label="${text('name')}" required></select>
      ${extra}<button>${text(label)}</button></form>`;
  }
  async function bindCatalog(category, suffix, after) {
    const form = content.querySelector('[data-catalog]');
    async function find() {
      const query = new URLSearchParams({ category, q: form.elements.q.value, limit: '100' });
      const data = await api('/catalog/items?' + query);
      const select = form.elements.template_id;
      select.replaceChildren(...data.items.map(item => new Option(
        [item.name, item.sub_title, item.gdpl, item.color ? '★' + item.color : ''].filter(Boolean).join(' · '), item.template_id)));
      select.disabled = data.items.length === 0;
      form.querySelector('button:not([type])').disabled = select.disabled;
    }
    form.querySelector('[data-search]').onclick = () => find().catch(reportError);
    form.elements.q.onkeydown = event => {
      if (event.key === 'Enter') { event.preventDefault(); find().catch(reportError); }
    };
    onSubmit('[data-catalog]', (_, values) => write(suffix, 'POST', values, null, false, after));
    await find();
  }

  function pagination(result) {
    const pages = Math.max(1, Math.ceil(result.total / result.size));
    return `<div class="toolbar account-pagination">${button('previous', 'data-page="' + (result.page - 1) + '"' + (result.page <= 1 ? ' disabled' : ''))}
      <span>${result.page} / ${pages} · ${result.total}</span>
      ${button('next', 'data-page="' + (result.page + 1) + '"' + (result.page >= pages ? ' disabled' : ''))}</div>`;
  }

  if (tab === 'presets') {
    const presets = ['fresh_start', 'story_replay', 'clean_bag_keep_currency', 'full_sandbox'];
    const modules = ['levels', 'guides', 'player_level', 'inventory', 'characters', 'currencies', 'misc'];
    const shared = ['keep', 'zero', 'full'];
    const subOptions = (parent, keys) => `<details><summary>${text(parent)}</summary><div class="toolbar">${keys.map(key =>
      `<label>${text(key)} <select name="${parent}.${key}"><option value="">↳</option>
        ${options(['achievements', 'gacha', 'shop'].includes(key) ? shared.slice(0, 2) : shared)}</select></label>`).join('')}</div></details>`;
    const extra = {
      levels: `<select name="levels.scope" aria-label="${text('levels')}">${options(['all', 'chapter'], 'all')}</select>`,
      guides: `<select name="guides.scope" aria-label="${text('guides')}">${options(['all', 'prologue'], 'all')}</select>`,
      inventory: subOptions('inventory', ['supplies', 'weapons', 'supports', 'skins']),
      characters: `<label><input type="checkbox" name="max_out"> ${text('maxOut')}</label>`,
      currencies: `<input name="preserve_ids" placeholder="${text('preserveIds')}" aria-label="${text('preserveIds')}">`,
      misc: subOptions('misc', ['achievements', 'gacha', 'shop', 'riki', 'dorm'])
    };
    const backups = await get('/backups');
    content.innerHTML = `<div class="cards">${presets.map(key => `<div class="card account-preset"><strong>${text(key)}</strong>
      <p>${text(key + '_info')}</p>${button('apply', 'data-preset="' + key + '"')}</div>`).join('')}</div>
      <form data-modules>${table(['module', 'mode', 'scope'], modules.map(key => `<tr><th>${text(key)}</th>
        <td><select name="${key}" aria-label="${text(key)}">${options(shared, 'keep')}</select></td><td>${extra[key] || ''}</td></tr>`).join(''))}
        <button class="account-apply">${text('applySelected')}</button></form>
      <details class="account-details"><summary>${text('backups')} · ${backups.items.length}</summary>
        ${table(['backup', ''], backups.items.map(row => `<tr><td class="mono">${esc(row.id)}</td>
          <td>${button('restore', 'data-restore="' + esc(row.id) + '"')}</td></tr>`).join(''))}</details>`;
    onClick('[data-preset]', el => write('/preset', 'POST', { preset: el.dataset.preset },
      accountText(el.dataset.preset + '_info'), el.dataset.preset === 'fresh_start'));
    onClick('[data-restore]', el => write('/backups/' + encodeURIComponent(el.dataset.restore) + '/restore', 'POST', {}, accountText('restore') + ' ' + el.dataset.restore + '?'));
    onSubmit('[data-modules]', (_, values) => {
      const selected = Object.fromEntries(modules.map(key => [key, { mode: values[key] }]));
      for (const [key, value] of Object.entries(values)) {
        if (!key.includes('.') || !value) continue;
        const [module, sub] = key.split('.');
        selected[module][sub] = value;
      }
      selected.characters.max_out = values.max_out === 'on';
      selected.currencies.preserve_ids = values.preserve_ids.split(',').map(id => id.trim()).filter(Boolean);
      const changes = modules.filter(key => selected[key].mode !== 'keep' ||
        Object.entries(selected[key]).some(([field, value]) => field !== 'mode' && ['zero', 'full'].includes(value)));
      if (changes.length) return write('/modules', 'POST', { modules: selected }, changes.map(accountText).join(', '));
    });
  } else if (tab === 'characters') {
    const data = await get('/characters');
    const fields = ['level', 'exp', 'break', 'evolue', 'proLevel', 'trust', 'skinId', 'weaponUniqueId'];
    const names = new Map(data.items.map(row => [row.guid, row.name]));
    content.innerHTML = catalogForm('addCharacter') + table(['name', 'GDPL', 'characters'], data.items.map(row =>
      `<tr><td>${esc(row.name)}<div class="muted">${esc(row.sub_title || '')}</div></td><td>${esc(row.gdpl || row.template_id)}</td>
        <td><span class="muted">${[
          row.weapon_name ? `${accountText('weaponPrefix')}: ${row.weapon_name}` : '',
          row.skin_name ? `${accountText('skinPrefix')}: ${row.skin_name}` : '',
          row.supports.some(item => item.name) ? `${accountText('supportPrefix')}: ${row.supports.map(item => item.name).filter(Boolean).join(' / ')}` : ''
        ].filter(Boolean).map(esc).join(' · ')}</span>
        <form class="account-edit" data-character="${row.guid}">${fields.map(key => namedNumber(key, row[{ proLevel: 'pro_level', skinId: 'skin_id', weaponUniqueId: 'weapon_unique_id' }[key] || key])).join('')}
        <button>${text('save')}</button>${button('remove', 'class="danger ghost" data-delete-character="' + row.guid + '"' + (data.items.length <= 1 ? ' disabled' : ''))}</form></td></tr>`).join('')) +
      table(['characters', 'name'], data.lineups.map(row => `<tr><td>${esc(row.name)}</td><td>${[row.member1, row.member2, row.member3].map(id => names.get(id)).filter(Boolean).map(esc).join(' · ')}</td></tr>`).join(''));
    onSubmit('[data-character]', (form, values) => write('/characters/' + form.dataset.character, 'PATCH', values));
    onClick('[data-delete-character]', button => write('/characters/' + button.dataset.deleteCharacter, 'DELETE', {}, accountText('deleteCharacter')));
    await bindCatalog('character', '/characters');
  } else if (tab === 'inventory' || tab === 'progress') {
    const isInventory = tab === 'inventory';
    const filters = isInventory ? ['items', 'weapons', 'skins', 'supports'] : ['chapter', 'dlc', 'daily', 'role', 'guide', 'vircapture'];
    let selected = filters[0];
    let query = '';
    let page = 1;
    if (!isInventory) {
      content.innerHTML = `<form class="account-edit" data-profile>${['level', 'exp', 'vigor'].map(key => namedNumber(key, profile[key])).join('')}
        ${['name', 'signature'].map(key => `<label>${text(key)} <input name="${key}" value="${esc(profile[key] || '')}"></label>`).join('')}<button>${text('save')}</button></form>
        <div class="account-edit">${[[0, 4, 'prologue', profile.prologue, 5], [1, 187, 'beginner', profile.beginner, 2], [3, 128, 'vircapture_level', profile.vircapture_level, 999], [2, 128, 'vircapture_exp', profile.vircapture_exp, 999999999]].map(([id, gid, key, value, max]) =>
          `<form data-quick-guide="${id}" class="toolbar"><input type="hidden" name="gid" value="${gid}"><label>${text(key)} ${number('value', value, 'max="' + max + '"')}</label><button>${text('save')}</button></form>`).join('')}</div>`;
      onSubmit('[data-profile]', (_, values) => write('/profile', 'PATCH', values));
      onSubmit('[data-quick-guide]', (form, values) => write('/progress/guide/' + form.dataset.quickGuide, 'PATCH', values));
    }
    content.insertAdjacentHTML('beforeend', `<div class="toolbar"><div class="account-filters">${filters.map(key => button(key, 'data-filter="' + key + '" class="ghost"')).join('')}</div>
      <form class="toolbar" data-filter-search><input name="q" type="search" placeholder="${text('search')}" aria-label="${text('search')}"><button>${text('search')}</button></form></div>
      <div data-results></div>`);
    const results = content.querySelector('[data-results]');
    let revision = 0;
    async function refresh() {
      const current = ++revision;
      const refreshFilter = selected;
      const queryString = new URLSearchParams({ [isInventory ? 'tab' : 'scope']: selected, q: query, page });
      const data = await get('/' + tab + '?' + queryString);
      if (current !== revision || location.hash !== hash) return;
      content.querySelectorAll('[data-filter]').forEach(el => el.setAttribute('aria-pressed', String(el.dataset.filter === selected)));
      if (isInventory) {
        const affixCatalog = Array.isArray(data.affix_catalog) ? data.affix_catalog : [];
        const affixById = new Map(affixCatalog.map(a => [a.id, a]));
        const renderSupportAffixes = row => {
          if (selected !== 'supports' || !affixCatalog.length) return '';
          const slots = Array.isArray(row.affixes) ? row.affixes : [{ slot: 1, id: 0, tier: 0 }, { slot: 2, id: 0, tier: 0 }, { slot: 3, id: 0, tier: 0 }];
          return slots.map(({ slot, id, tier }) => {
            const cur = affixById.get(id);
            const idOptions = [`<option value="0">${text('none')}</option>`].concat(affixCatalog.map(a => {
              const range = a.tiers.length > 1 ? `${a.tiers[0]}~${a.tiers[a.tiers.length - 1]}` : (a.tiers[0] || '');
              return `<option value="${a.id}" ${a.id === id ? 'selected' : ''}>${esc(a.name)} (${esc(range)}) [#${a.id}]</option>`;
            })).join('');
            const tierOptions = cur ? cur.tiers.map((val, idx) =>
              `<option value="${idx + 1}" ${(idx + 1) === tier ? 'selected' : ''}>T${idx + 1}: ${esc(val)}</option>`).join('')
              : `<option value="0">-</option>`;
            return `<label>${text('affix' + slot)} <select name="affix${slot}_id" data-affix-slot="${slot}">${idOptions}</select>` +
              `<select name="affix${slot}_tier" ${cur ? '' : 'disabled'}>${tierOptions}</select></label>`;
          }).join('');
        };
        results.innerHTML = catalogForm('addItem', selected === 'items' ? namedNumber('count', 1) : selected === 'skins' ? '' : namedNumber('level', 1)) +
          table(['name', 'GDPL', 'inventory'], data.items.map(row => `<tr><td>${esc(row.name)} <small>#${row.unique_id}</small></td><td>${esc(row.gdpl || row.template_id)}</td>
            <td><form class="account-edit" data-item="${row.unique_id}">${selected === 'items' ? namedNumber('count', row.count) : ''}
              ${selected === 'weapons' || selected === 'supports' ? namedNumber('level', row.level) + namedNumber('exp', row.exp) : ''}
              ${selected === 'weapons' ? namedNumber('break', row.break) + namedNumber('evolue', row.evolue) : ''}
              ${renderSupportAffixes(row)}
              <label><input type="checkbox" name="locked" ${row.locked ? 'checked' : ''}> ${text('locked')}</label><button>${text('save')}</button>
              ${button('remove', 'data-remove-item="' + row.unique_id + '" class="danger ghost"')}</form></td></tr>`).join(''));
        if (selected === 'supports' && affixCatalog.length) {
          results.querySelectorAll('select[data-affix-slot]').forEach(sel => {
            sel.onchange = () => {
              const slot = sel.dataset.affixSlot;
              const tierSel = sel.form.elements[`affix${slot}_tier`];
              const info = affixById.get(Number(sel.value));
              if (!info) {
                tierSel.innerHTML = '<option value="0">-</option>';
                tierSel.disabled = true;
              } else {
                tierSel.innerHTML = info.tiers.map((val, idx) => `<option value="${idx + 1}" ${idx === info.tiers.length - 1 ? 'selected' : ''}>T${idx + 1}: ${esc(val)}</option>`).join('');
                tierSel.disabled = false;
              }
            };
          });
        }
        onSubmit('[data-item]', (form, values) => write('/inventory/' + refreshFilter + '/' + form.dataset.item, 'PATCH',
          { ...values, locked: values.locked === 'on' }, null, false, refresh));
        onClick('[data-remove-item]', el => write('/inventory/' + refreshFilter + '/' + el.dataset.removeItem, 'DELETE', {}, accountText('deleteItem'), false, refresh));
        await bindCatalog({ weapons: 'weapon', skins: 'skin', supports: 'support', items: 'items' }[selected], '/inventory', refresh);
      } else {
        const isGuide = selected === 'guide' || selected === 'vircapture';
        results.innerHTML = table(['name', 'ID', 'progress'], data.items.map(row => `<tr><td>${esc(selected === 'guide' && row.id === 0 ? accountText('prologue') : selected === 'guide' && row.gid === 187 ? accountText('beginner') : row.name)}
          <div class="muted">${esc(row.chapter || '')}</div></td><td>${row.id}</td><td><form class="account-edit" data-progress="${row.id}">
          ${isGuide ? `<input type="hidden" name="gid" value="${row.gid}">${namedNumber('value', row.value)}` : namedNumber('stars', row.stars, 'max="7"') + namedNumber('passes', row.passes)}
          <button>${text('save')}</button>${isGuide ? '' : button('zero', 'data-level="' + row.id + '" data-action="zero" class="ghost"') + button('fullStars', 'data-level="' + row.id + '" data-action="full" class="ghost"')}
          </form></td></tr>`).join(''));
        onSubmit('[data-progress]', (form, values) => write('/progress/' + (isGuide ? 'guide' : 'level') + '/' + form.dataset.progress, 'PATCH', values, null, false, refresh));
        onClick('[data-level]', el => write('/progress/level/' + el.dataset.level, 'PATCH', { action: el.dataset.action }, null, false, refresh));
      }
      if (current !== revision) return;
      results.insertAdjacentHTML('beforeend', pagination(data));
      onClick('[data-page]', el => { page = Number(el.dataset.page); refresh().catch(reportError); });
    }
    onClick('[data-filter]', el => { selected = el.dataset.filter; page = 1; refresh().catch(reportError); });
    onSubmit('[data-filter-search]', (_, values) => { query = values.q; page = 1; return refresh(); });
    await refresh();
  } else {
    const currencies = await get('/currencies');
    content.innerHTML = table(['name', 'ID', 'amount'], currencies.items.map(row => `<tr><td>${esc(row.name)}</td><td>${row.id}</td>
      <td><form class="account-edit" data-currency="${row.id}">${number('amount', row.amount)}<button>${text('save')}</button></form></td></tr>`).join('')) +
      `<details class="account-details"><summary>${text('attrs')}</summary>
      <form class="toolbar" data-filter-attrs>${['gid', 'sid'].map(key => namedNumber(key, '')).join('')}<button>${text('search')}</button></form>
      <form class="toolbar" data-add-attr>${['gid', 'sid', 'value'].map(key => namedNumber(key, '', 'required')).join('')}<button>${text('save')}</button></form>
      <div data-attr-results></div></details>`;
    let attrQuery = {};
    async function refreshAttrs() {
      const query = new URLSearchParams(Object.entries(attrQuery).filter(([, value]) => value !== ''));
      const data = await get('/attrs?' + query);
      content.querySelector('[data-attr-results]').innerHTML = table(['gid', 'sid', 'value', ''], data.items.map(row =>
        `<tr><td>${row.gid}</td><td>${row.sid}</td><td><form class="account-edit" data-attr="${row.gid}/${row.sid}">${number('value', row.val)}<button>${text('save')}</button></form></td>
        <td>${button('remove', 'data-remove-attr="' + row.gid + '/' + row.sid + '" class="danger ghost"')}</td></tr>`).join('')) +
        `<details class="account-details"><summary>${text('strings')}</summary>${table(['gid', 'sid', 'value'], data.strings.map(row =>
          `<tr><td>${row.gid}</td><td>${row.sid}</td><td class="account-attr-string">${esc(row.val)}</td></tr>`).join(''))}</details>`;
      onSubmit('[data-attr]', (form, values) => write('/attrs/' + form.dataset.attr, 'PUT', values, null, false, refreshAttrs));
      onClick('[data-remove-attr]', el => write('/attrs/' + el.dataset.removeAttr, 'DELETE', {}, accountText('remove') + '?', false, refreshAttrs));
    }
    onSubmit('[data-currency]', (form, values) => write('/currencies/' + form.dataset.currency, 'PATCH', values));
    onSubmit('[data-filter-attrs]', (_, values) => { attrQuery = values; return refreshAttrs(); });
    onSubmit('[data-add-attr]', (_, values) => write('/attrs/' + values.gid + '/' + values.sid, 'PUT', { value: values.value }, null, false, refreshAttrs));
  }
}
