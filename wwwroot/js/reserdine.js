(() => {
  let restaurants = [];
  let bookings = [];
  let staffBookings = [];
  let staffRestaurant = null;
  let selectedRestaurant = null;
  let staffStatus = 'All';
  let currentBooking = null;
  let currentUser = null;
  let pendingRestaurantId = null;
  let pendingPage = null;
  let adminRestaurants = [];
  let adminCustomers = [];
  let adminReservations = [];
  const $ = (selector, root = document) => root.querySelector(selector);
  const esc = value => String(value ?? '').replace(/[&<>"']/g, ch => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[ch]);
  const today = () => { const date = new Date(); return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`; };
  const prettyDate = value => new Date(`${value}T12:00:00`).toLocaleDateString('en-PH', { weekday: 'short', month: 'short', day: 'numeric' });

  async function api(url, options = {}) {
    const method = (options.method || 'GET').toUpperCase();
    const headers = { ...(options.body ? { 'Content-Type': 'application/json' } : {}), ...options.headers };
    if (!['GET', 'HEAD', 'OPTIONS'].includes(method)) {
      const tokenResponse = await fetch('/api/auth/antiforgery-token');
      const tokenBody = await tokenResponse.json().catch(() => null);
      if (!tokenResponse.ok || !tokenBody?.requestToken)
        throw new Error(tokenBody?.message || `Could not prepare request protection (${tokenResponse.status}).`);
      headers['X-CSRF-TOKEN'] = tokenBody.requestToken;
    }
    const response = await fetch(url, { ...options, headers });
    const body = response.status === 204 ? null : await response.json().catch(() => null);
    if (!response.ok) {
      const error = new Error(body?.message || `Request failed (${response.status}).`);
      error.status = response.status;
      throw error;
    }
    return body;
  }

  function message(text, isError = true) {
    let element = $('#app-message');
    if (!element) {
      element = document.createElement('div');
      element.id = 'app-message';
      element.className = 'app-message';
      element.setAttribute('role', 'alert');
      $('.app-shell').prepend(element);
    }
    element.textContent = text;
    element.classList.toggle('message-error', isError);
    element.classList.remove('hidden');
    window.clearTimeout(element.dismissTimer);
    element.dismissTimer = window.setTimeout(() => element.classList.add('hidden'), 5500);
  }

  function updateAccountUI() {
    const authenticated = Boolean(currentUser);
    $('#account-label').textContent = authenticated ? currentUser.name : 'Sign in';
    $('#account-avatar').textContent = authenticated ? currentUser.name.charAt(0).toUpperCase() : 'G';
    $('#restaurants-nav').classList.toggle('hidden', Boolean(currentUser && currentUser.role !== 'Customer'));
    $('#reservations-nav').classList.toggle('hidden', Boolean(currentUser && currentUser.role !== 'Customer'));
    $('#staff-nav').classList.toggle('hidden', currentUser?.role !== 'RestaurantAdmin');
    $('#admin-nav').classList.add('hidden');
    $('#admin-reservations-nav').classList.toggle('hidden', currentUser?.role !== 'SuperAdmin');
  }

  async function loadCurrentUser() {
    try {
      currentUser = await api('/api/auth/me');
    } catch (error) {
      if (error.status !== 401) message(error.message);
      currentUser = null;
    }
    updateAccountUI();
    if (currentUser?.role === 'SuperAdmin') await go('admin-reservations');
  }

  async function go(page) {
    if (currentUser?.role === 'SuperAdmin' && !['account', 'admin-reservations'].includes(page))
      page = 'admin-reservations';
    if (page === 'account' && !currentUser) page = 'auth';
    if (page === 'reservations' && !currentUser) {
      pendingPage = 'reservations';
      page = 'auth';
    } else if (page === 'reservations' && currentUser.role !== 'Customer') {
      page = 'home';
    }
    if (page === 'staff' && currentUser?.role !== 'RestaurantAdmin') page = currentUser ? 'home' : 'auth';
    if (page === 'admin' && currentUser?.role !== 'SuperAdmin') page = currentUser ? 'home' : 'auth';
    if (page === 'admin-reservations' && currentUser?.role !== 'SuperAdmin') page = currentUser ? 'home' : 'auth';
    document.querySelectorAll('.page').forEach(section => section.classList.toggle('hidden', section.id !== `page-${page}`));
    document.querySelectorAll('.nav-link').forEach(button => button.classList.toggle('active', button.dataset.page === page || (['booking', 'confirmation'].includes(page) && button.dataset.page === 'home')));
    if (page === 'reservations') await loadBookings();
    if (page === 'staff') await loadStaff();
    if (page === 'admin') await loadAdminRestaurants();
    if (page === 'admin-reservations') await loadAdminReservations();
    if (page === 'account') renderAccount();
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }

  function renderRestaurants() {
    $('#restaurant-grid').innerHTML = restaurants.map(place => `<article class="restaurant-card${selectedRestaurant?.id === place.id ? ' selected' : ''}" data-restaurant-id="${esc(place.id)}"><div class="restaurant-photo" aria-hidden="true"></div><div class="restaurant-info"><div class="restaurant-name"><h3>${esc(place.name)}</h3><span class="rating"><b>★</b> ${esc(place.rating)}</span></div><div class="restaurant-meta">${esc(place.cuisine)} · ${esc(place.area)} · ${esc(place.hours)}</div><div class="restaurant-bottom"><span class="availability">${esc(place.tables)}</span>${!place.isAvailable ? '<button class="book-small" disabled>Tonight is full</button>' : `<button class="book-small" data-book="${esc(place.id)}">Select restaurant <span>→</span></button>`}</div></div></article>`).join('') || '<div class="empty-state"><span>⌕</span><h2>No restaurants available.</h2></div>';
    $('#restaurant-grid').querySelectorAll('[data-book]').forEach(button => button.addEventListener('click', () => openBooking(button.dataset.book)));
  }

  async function refreshRestaurantAvailability() {
    try {
      restaurants = await api('/api/restaurants');
      renderRestaurants();
      return true;
    } catch (error) {
      message(`Could not refresh restaurant availability: ${error.message}`);
      return false;
    }
  }

  function openBooking(id) {
    selectedRestaurant = restaurants.find(place => place.id === id);
    if (!selectedRestaurant) return;
    if (!currentUser || currentUser.role !== 'Customer') {
      pendingRestaurantId = id;
      void go('auth');
      return;
    }
    $('#booking-restaurant').innerHTML = `${esc(selectedRestaurant.name)}<span>${esc(selectedRestaurant.cuisine)} · ${esc(selectedRestaurant.area)} · ${esc(selectedRestaurant.hours)}</span>`;
    $('#booking-customer-name').textContent = currentUser.name;
    $('#booking-customer-phone').textContent = currentUser.phone;
    $('#booking-form').reset();
    $('#booking-date').min = today();
    $('#booking-date').value = today();
    $('#empty-reservation').classList.add('hidden');
    $('#booking-form').classList.remove('hidden');
    renderRestaurants();
  }

  async function loadBookings() {
    $('#reservation-count').textContent = '0';
    if (!currentUser || currentUser.role !== 'Customer') { bookings = []; renderBookings(); return; }
    try { bookings = await api('/api/reservations'); renderBookings(); }
    catch (error) { message(error.message); }
  }

  function renderBookings() {
    $('#reservation-count').textContent = bookings.filter(item => item.status !== 'Cancelled').length;
    const list = $('#reservation-list');
    if (!bookings.length) {
      list.innerHTML = '<div class="empty-state"><span>✳</span><h2>Your next great meal starts here.</h2><p>Your reservations will appear here after you book.</p><button class="primary-button" data-page="home">Explore restaurants <span>→</span></button></div>';
    } else {
      list.innerHTML = [...bookings].reverse().map(item => `<article class="reservation-card"><div class="reservation-time"><strong>${esc(item.time)}</strong><span>${esc(prettyDate(item.date))}</span></div><div class="reservation-details"><h3>${esc(item.restaurant)}</h3><p>${esc(item.guests)} guests · ${esc(item.name)}</p><div class="reservation-ref">REF. ${esc(item.reference)}</div></div><div class="reservation-right"><span class="status ${item.status === 'Confirmed' ? 'status-confirmed' : item.status === 'Cancelled' || item.status === 'Declined' ? 'status-cancelled' : 'status-pending'}">${esc(item.status === 'Pending' ? 'Pending confirmation' : item.status)}</span>${!['Cancelled', 'Declined'].includes(item.status) ? `<button class="outline-button cancel-booking" data-id="${esc(item.id)}">Cancel</button>` : ''}</div></article>`).join('');
      list.querySelectorAll('.cancel-booking').forEach(button => button.addEventListener('click', () => { void cancelBooking(button.dataset.id); }));
    }
    list.querySelectorAll('[data-page]').forEach(button => button.addEventListener('click', () => { void go(button.dataset.page); }));
  }

  async function cancelBooking(id) {
    try {
      await api(`/api/reservations/${encodeURIComponent(id)}/cancel`, { method: 'POST' });
      saveCurrentStatus(id, 'Cancelled');
      renderBookings();
      await refreshRestaurantAvailability();
    } catch (error) { message(error.message); }
  }

  function saveCurrentStatus(id, status) {
    const item = bookings.find(booking => String(booking.id) === String(id));
    if (item) item.status = status;
  }

  async function loadStaff() {
    try {
      [staffBookings, staffRestaurant] = await Promise.all([
        api('/api/staff/reservations'),
        api('/api/staff/restaurant')
      ]);
      renderStaff();
      renderStaffAvailability();
    }
    catch (error) { message(error.message); }
  }

  function renderStaffAvailability() {
    if (!staffRestaurant) return;
    const input = $('#available-tables-input');
    input.value = staffRestaurant.availableTables ?? '';
    $('#staff-availability-current').textContent = staffRestaurant.availableTables == null
      ? `Current listing: ${staffRestaurant.availability}`
      : `${staffRestaurant.availableTables} ${staffRestaurant.availableTables === 1 ? 'table' : 'tables'} available`;
    $('#save-availability-button').disabled = false;
  }

  function renderAccount() {
    if (!currentUser) return;
    $('#profile-name').textContent = currentUser.name;
    $('#profile-username').textContent = `Username: ${currentUser.username}`;
    $('#profile-role').textContent = currentUser.role === 'RestaurantAdmin'
      ? `Restaurant admin · ${restaurants.find(place => place.id === currentUser.restaurantId)?.name || 'Assigned restaurant'}`
      : currentUser.role === 'SuperAdmin' ? 'Super Admin' : 'Customer account';
    $('#profile-avatar').textContent = currentUser.name.charAt(0).toUpperCase();
    $('#account-reservations-button').classList.toggle('hidden', currentUser.role !== 'Customer');
  }

  async function loadAdminRestaurants() {
    try {
      [adminRestaurants, adminCustomers] = await Promise.all([
        api('/api/admin/restaurants'),
        api('/api/admin/customers')
      ]);
      renderAdminRestaurants();
    } catch (error) { message(error.message); }
  }

  async function loadAdminReservations() {
    try {
      adminReservations = await api('/api/admin/reservations');
      renderAdminReservations();
    } catch (error) { message(error.message); }
  }

  function renderAdminReservations() {
    const list = $('#admin-reservations');
    $('#admin-reservation-count').textContent = `${adminReservations.length} upcoming`;
    if (!adminReservations.length) {
      list.innerHTML = '<div class="empty-state"><span>✳</span><h2>No upcoming user reservations.</h2><p>New reservations will appear here.</p></div>';
      return;
    }

    list.innerHTML = adminReservations.map(item => `<article class="reservation-card admin-reservation-card"><div class="reservation-time"><strong>${esc(item.time)}</strong><span>${esc(prettyDate(item.date))}</span></div><div class="reservation-details"><h3>${esc(item.restaurant)}</h3><p>${esc(item.guests)} guests · ${esc(item.name)} · ${esc(item.phone)}</p><div class="reservation-ref">REF. ${esc(item.reference)}</div></div><div class="reservation-right"><span class="status ${item.status === 'Confirmed' ? 'status-confirmed' : item.status === 'Cancelled' || item.status === 'Declined' ? 'status-cancelled' : 'status-pending'}">${esc(item.status === 'Pending' ? 'Pending confirmation' : item.status)}</span><div class="admin-reservation-actions">${item.status === 'Pending' ? `<button class="primary-button" data-reservation-status="Confirmed" data-id="${esc(item.id)}">Confirm</button>` : ''}${!['Cancelled', 'Declined'].includes(item.status) ? `<button class="outline-button" data-reservation-status="Cancelled" data-id="${esc(item.id)}">Cancel</button>` : ''}<button class="outline-button delete-button" data-delete-reservation="${esc(item.id)}">Delete</button></div></div></article>`).join('');
    list.querySelectorAll('[data-reservation-status]').forEach(button => button.addEventListener('click', () => {
      void setAdminReservationStatus(button.dataset.id, button.dataset.reservationStatus);
    }));
    list.querySelectorAll('[data-delete-reservation]').forEach(button => button.addEventListener('click', () => {
      const reservation = adminReservations.find(item => String(item.id) === button.dataset.deleteReservation);
      if (reservation) void deleteAdminReservation(reservation);
    }));
  }

  async function deleteAdminReservation(reservation) {
    if (!window.confirm(`Permanently delete reservation ${reservation.reference}? This cannot be undone.`)) return;
    try {
      await api(`/api/admin/reservations/${encodeURIComponent(reservation.id)}`, { method: 'DELETE' });
      adminReservations = await api('/api/admin/reservations');
      renderAdminReservations();
      if (!['Cancelled', 'Declined'].includes(reservation.status) && !(await refreshRestaurantAvailability())) return;
      message('Reservation deleted permanently.', false);
    } catch (error) { message(error.message); }
  }

  async function setAdminReservationStatus(id, status) {
    try {
      await api(`/api/admin/reservations/${encodeURIComponent(id)}/status`, {
        method: 'PUT',
        body: JSON.stringify({ status })
      });
      adminReservations = await api('/api/admin/reservations');
      renderAdminReservations();
      if (await refreshRestaurantAvailability())
        message(`Reservation ${status.toLowerCase()}.`, false);
    } catch (error) { message(error.message); }
  }

  function renderAdminRestaurants() {
    const available = adminRestaurants.filter(restaurant => !restaurant.adminUsername);
    $('#admin-forms').classList.toggle('hidden', available.length === 0);
    $('#admin-restaurant').innerHTML = available.length
      ? available.map(restaurant => `<option value="${esc(restaurant.id)}">${esc(restaurant.name)}</option>`).join('')
      : '<option value="">All restaurants have an admin</option>';
    $('#assign-admin-restaurant').innerHTML = available.length
      ? available.map(restaurant => `<option value="${esc(restaurant.id)}">${esc(restaurant.name)}</option>`).join('')
      : '<option value="">All restaurants have an admin</option>';
    $('#assign-admin-customer').innerHTML = adminCustomers.length
      ? adminCustomers.map(customer => `<option value="${esc(customer.id)}">${esc(customer.username)} · ${esc(customer.name)}</option>`).join('')
      : '<option value="">Create a customer account first</option>';
    $('#assign-admin-customer').disabled = adminCustomers.length === 0;
    $('#assign-admin-submit').disabled = adminCustomers.length === 0;
    $('#assign-admin-note').classList.toggle('hidden', adminCustomers.length > 0);
    $('#admin-list').innerHTML = adminRestaurants.map(restaurant => `<div class="admin-list-item"><strong>${esc(restaurant.name)}</strong><span>${restaurant.adminUsername ? esc(restaurant.adminUsername) : 'No admin assigned'}</span></div>`).join('');
  }

  function switchAuthForm(formName) {
    const isLogin = formName === 'login';
    $('#login-form').classList.toggle('hidden', !isLogin);
    $('#register-form').classList.toggle('hidden', isLogin);
    document.querySelectorAll('.auth-tab').forEach(button => button.classList.toggle('active', button.dataset.authForm === formName));
  }

  async function submitAccountForm(form, endpoint) {
    const data = Object.fromEntries(new FormData(form).entries());
    const isLogin = endpoint === '/api/auth/login';
    const loginError = $('#login-error');
    if (isLogin) {
      loginError.textContent = '';
      loginError.classList.add('hidden');
    }
    try {
      currentUser = await api(endpoint, { method: 'POST', body: JSON.stringify(data) });
      updateAccountUI();
      form.reset();
      if (pendingRestaurantId && currentUser.role === 'Customer') {
        const restaurantId = pendingRestaurantId;
        pendingRestaurantId = null;
        pendingPage = null;
        await go('home');
        openBooking(restaurantId);
      } else {
        pendingRestaurantId = null;
        const destination = pendingPage || (currentUser.role === 'SuperAdmin' ? 'admin-reservations' : currentUser.role === 'RestaurantAdmin' ? 'staff' : 'home');
        pendingPage = null;
        await go(destination);
      }
    } catch (error) {
      if (!isLogin) {
        message(error.message);
        return;
      }

      loginError.textContent = error.status === 401
        ? 'Username or password is incorrect.'
        : error.status === undefined
          ? 'Unable to connect. Please check your connection and try again.'
          : error.message;
      loginError.classList.remove('hidden');
    }
  }

  function renderStaff() {
    const upcomingBookings = staffBookings;
    const restaurantName = restaurants.find(place => place.id === currentUser?.restaurantId)?.name || 'your restaurant';
    $('.staff-top > div:first-child > p').textContent = `Upcoming reservations at ${restaurantName}.`;
    const confirmed = upcomingBookings.filter(item => item.status === 'Confirmed').length;
    const pending = upcomingBookings.filter(item => item.status === 'Pending').length;
    $('#stat-total').textContent = String(upcomingBookings.length).padStart(2, '0');
    $('#stat-confirmed').textContent = String(confirmed).padStart(2, '0');
    $('#stat-pending').textContent = String(pending).padStart(2, '0');
    $('#filter-all-count').textContent = upcomingBookings.length;
    $('#filter-pending-count').textContent = pending;
    $('#filter-confirmed-count').textContent = confirmed;
    const rows = upcomingBookings.filter(item => staffStatus === 'All' || item.status === staffStatus).slice().sort((a, b) => a.date.localeCompare(b.date) || a.time.localeCompare(b.time));
    $('#staff-table').innerHTML = rows.length ? rows.map(item => `<div class="staff-row"><div class="staff-row-time">${esc(prettyDate(item.date))}<small>${esc(item.time)}</small></div><div class="staff-guest"><strong>${esc(item.name)}</strong><span>${esc(item.phone)} · ${esc(item.guests)} guests · ${item.isWalkIn ? 'Walk-in / phone' : 'Reservation'}</span></div><div class="table-number">${esc(item.table || 'Assign table')}</div><div class="status ${item.status === 'Confirmed' ? 'status-confirmed' : item.status === 'Cancelled' || item.status === 'Declined' ? 'status-cancelled' : 'status-pending'}">${esc(item.status)}</div><div class="staff-actions">${item.status === 'Pending' ? `<button class="staff-action" data-action="Confirmed" data-id="${esc(item.id)}">Confirm</button><button class="staff-action decline" data-action="Declined" data-id="${esc(item.id)}">Decline</button>` : item.status === 'Confirmed' ? `<button class="staff-action decline" data-action="Cancelled" data-id="${esc(item.id)}">Cancel</button>` : ''}</div></div>`).join('') : '<div class="empty-state"><span>✳</span><h2>Nothing on the list.</h2><p>No upcoming reservations match this filter.</p></div>';
    $('#staff-table').querySelectorAll('[data-action]').forEach(button => button.addEventListener('click', () => { void setStatus(button.dataset.id, button.dataset.action); }));
  }

  async function setStatus(id, status) {
    try {
      await api(`/api/staff/reservations/${encodeURIComponent(id)}/status`, { method: 'PUT', body: JSON.stringify({ status }) });
      await loadStaff();
      await refreshRestaurantAvailability();
    } catch (error) { message(error.message); }
  }

  document.querySelectorAll('[data-page]').forEach(button => button.addEventListener('click', () => { void go(button.dataset.page); }));
  document.querySelectorAll('.nav-link').forEach(button => button.addEventListener('click', () => { void go(button.dataset.page); }));
  $('#account-button').addEventListener('click', () => { void go(currentUser ? 'account' : 'auth'); });
  document.querySelectorAll('.auth-tab').forEach(button => button.addEventListener('click', () => switchAuthForm(button.dataset.authForm)));
  $('#login-form').addEventListener('input', () => {
    $('#login-error').textContent = '';
    $('#login-error').classList.add('hidden');
  });
  $('#login-form').addEventListener('submit', event => { event.preventDefault(); if (event.currentTarget.reportValidity()) void submitAccountForm(event.currentTarget, '/api/auth/login'); });
  const registerPassword = $('#register-form [name="password"]');
  const confirmPassword = $('#register-form [name="confirmPassword"]');
  const registerPhone = $('#register-form [name="phone"]');
  const validatePasswordConfirmation = () => {
    confirmPassword.setCustomValidity(confirmPassword.value && confirmPassword.value !== registerPassword.value ? 'Passwords do not match.' : '');
  };
  registerPhone.addEventListener('input', () => {
    const digits = registerPhone.value.replace(/\D/g, '').slice(0, 11);
    if (registerPhone.value !== digits) registerPhone.value = digits;
  });
  registerPassword.addEventListener('input', validatePasswordConfirmation);
  confirmPassword.addEventListener('input', validatePasswordConfirmation);
  $('#register-form').addEventListener('submit', event => {
    event.preventDefault();
    validatePasswordConfirmation();
    if (event.currentTarget.reportValidity()) void submitAccountForm(event.currentTarget, '/api/auth/register');
  });
  $('#logout-button').addEventListener('click', async () => {
    try {
      await api('/api/auth/logout', { method: 'POST' });
      currentUser = null;
      updateAccountUI();
      await go('home');
      message('You have signed out.', false);
    } catch (error) { message(error.message); }
  });
  document.querySelectorAll('.staff-filter').forEach(button => button.addEventListener('click', () => {
    staffStatus = button.dataset.status;
    document.querySelectorAll('.staff-filter').forEach(filter => filter.classList.toggle('active', filter === button));
    renderStaff();
  }));

  $('#availability-form').addEventListener('submit', async event => {
    event.preventDefault();
    if (!event.currentTarget.reportValidity()) return;
    const availableTables = Number.parseInt($('#available-tables-input').value, 10);
    if (!Number.isSafeInteger(availableTables) || availableTables < 0 || availableTables > 7) {
      message('Enter a valid number of available tables.');
      return;
    }
    try {
      staffRestaurant = await api('/api/staff/restaurant/availability', {
        method: 'PUT',
        body: JSON.stringify({ availableTables })
      });
      await refreshRestaurantAvailability();
      renderStaffAvailability();
      message('Available tables updated.', false);
    } catch (error) { message(error.message); }
  });

  $('#admin-form').addEventListener('submit', async event => {
    event.preventDefault();
    if (!event.currentTarget.reportValidity()) return;
    const data = Object.fromEntries(new FormData(event.currentTarget).entries());
    try {
      await api('/api/admin/restaurant-admins', { method: 'POST', body: JSON.stringify(data) });
      event.currentTarget.reset();
      await loadAdminRestaurants();
      message('Restaurant admin account created.', false);
    } catch (error) { message(error.message); }
  });

  $('#assign-admin-form').addEventListener('submit', async event => {
    event.preventDefault();
    if (!event.currentTarget.reportValidity()) return;
    const data = Object.fromEntries(new FormData(event.currentTarget).entries());
    data.customerId = Number.parseInt(data.customerId, 10);
    try {
      await api('/api/admin/restaurant-admins/assign', { method: 'POST', body: JSON.stringify(data) });
      await loadAdminRestaurants();
      message('Account assigned as restaurant admin. Sign out and sign in again to open the admin page.', false);
    } catch (error) { message(error.message); }
  });

  const resetAvailabilityButton = $('#reset-all-availability');
  if (resetAvailabilityButton) {
    resetAvailabilityButton.addEventListener('click', async event => {
      if (!window.confirm('Restore all restaurants to 7 available tables? Existing reservations will remain unchanged.')) return;
      const button = event.currentTarget;
      button.disabled = true;
      try {
        const result = await api('/api/admin/restaurants/reset-availability', { method: 'POST' });
        if (await refreshRestaurantAvailability())
          message(`Availability reset for ${result.restaurantsReset} restaurants.`, false);
      } catch (error) {
        message(error.message);
      } finally {
        button.disabled = false;
      }
    });
  }

  $('#booking-form').addEventListener('submit', async event => {
    event.preventDefault();
    if (!event.currentTarget.reportValidity() || !selectedRestaurant) return;
    const data = new FormData(event.currentTarget);
    try {
      currentBooking = await api('/api/reservations', { method: 'POST', body: JSON.stringify({
        restaurantId: selectedRestaurant.id,
        date: data.get('date'), time: data.get('time'), guests: Number.parseInt(data.get('guests'), 10), note: data.get('note')
      }) });
      $('#confirmation-restaurant').innerHTML = `${esc(currentBooking.restaurant)}<span>${esc(prettyDate(currentBooking.date))} · ${esc(currentBooking.time)} · ${esc(currentBooking.guests)} guests</span>`;
      $('#reference-number').textContent = currentBooking.reference;
      const status = $('#page-confirmation .status');
      status.textContent = 'Pending confirmation';
      status.className = 'status status-pending';
      $('#cancel-current').disabled = false;
      $('#cancel-current').textContent = 'Cancel reservation';
      await go('confirmation');
      await refreshRestaurantAvailability();
    } catch (error) { message(error.message); }
  });

  $('#cancel-current').addEventListener('click', async () => {
    if (!currentBooking) return;
    try {
      await api(`/api/reservations/${encodeURIComponent(currentBooking.id)}/cancel`, { method: 'POST' });
      currentBooking.status = 'Cancelled';
      $('#cancel-current').textContent = 'Reservation cancelled';
      $('#cancel-current').disabled = true;
      const status = $('#page-confirmation .status');
      status.textContent = 'Cancelled';
      status.className = 'status status-cancelled';
      await refreshRestaurantAvailability();
    } catch (error) { message(error.message); }
  });

  $('#walkin-button').addEventListener('click', () => { $('#walkin-modal').classList.remove('hidden'); $('#walkin-form').elements.name.focus(); });
  $('#close-modal').addEventListener('click', () => $('#walkin-modal').classList.add('hidden'));
  $('#walkin-modal').addEventListener('click', event => { if (event.target === event.currentTarget) event.currentTarget.classList.add('hidden'); });
  $('#walkin-form').addEventListener('submit', async event => {
    event.preventDefault();
    if (!event.currentTarget.reportValidity()) return;
    const data = new FormData(event.currentTarget);
    try {
      await api('/api/staff/walk-ins', { method: 'POST', body: JSON.stringify({ name: data.get('name'), phone: data.get('phone') || '', date: today(), time: data.get('time'), guests: Number.parseInt(data.get('guests'), 10) }) });
      event.currentTarget.reset();
      $('#walkin-modal').classList.add('hidden');
      await loadStaff();
      await refreshRestaurantAvailability();
      message('Walk-in added to tonight’s reservations.', false);
    } catch (error) { message(error.message); }
  });

  const now = new Date();
  $('#staff-day').textContent = now.toLocaleDateString('en-PH', { weekday: 'long' }).toUpperCase();
  $('#staff-date').textContent = String(now.getDate()).padStart(2, '0');
  $('#staff-month').textContent = now.toLocaleDateString('en-PH', { month: 'long', year: 'numeric' }).toUpperCase();
  void loadCurrentUser();
  api('/api/restaurants').then(data => { restaurants = data; renderRestaurants(); }).catch(error => message(`Could not load restaurants: ${error.message}`));
})();
