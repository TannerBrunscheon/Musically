<script setup lang="ts">
import { ref } from 'vue';
import { leaguesApi } from '@/services/leaguesApi';
import {
  type LeagueHostInviteDto,
  type LeagueHostLookupDto,
  type LeagueMemberDto,
  LeagueMemberRole,
} from '@/types/leagues';

const props = defineProps<{
  slug: string;
  ownerUserId: string;
  members: LeagueMemberDto[];
  invites: LeagueHostInviteDto[];
}>();

const emit = defineEmits<{
  refresh: [];
}>();

const inviteEmail = ref('');
const latestInviteLink = ref('');
const lookupQuery = ref('');
const lookupResult = ref<LeagueHostLookupDto | null>(null);
const busy = ref(false);
const error = ref('');
const copied = ref(false);

async function createInvite() {
  error.value = '';
  busy.value = true;
  copied.value = false;
  try {
    const created = await leaguesApi.createInvite(props.slug, inviteEmail.value || undefined);
    const origin = typeof window !== 'undefined' ? window.location.origin : '';
    latestInviteLink.value = `${origin}/leagues/invite?token=${encodeURIComponent(created.inviteToken)}`;
    inviteEmail.value = '';
    emit('refresh');
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Failed to create invite.';
  } finally {
    busy.value = false;
  }
}

async function copyLatestLink() {
  if (!latestInviteLink.value || typeof navigator === 'undefined') return;
  await navigator.clipboard.writeText(latestInviteLink.value);
  copied.value = true;
}

async function revokeInvite(inviteId: string) {
  error.value = '';
  busy.value = true;
  try {
    await leaguesApi.revokeInvite(props.slug, inviteId);
    emit('refresh');
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Failed to revoke invite.';
  } finally {
    busy.value = false;
  }
}

async function lookupHost() {
  error.value = '';
  lookupResult.value = null;
  if (lookupQuery.value.trim().length < 2) return;
  busy.value = true;
  try {
    lookupResult.value = await leaguesApi.lookupUserExact(props.slug, lookupQuery.value.trim());
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'No matching account found.';
  } finally {
    busy.value = false;
  }
}

async function connectFoundHost() {
  if (!lookupResult.value) return;
  error.value = '';
  busy.value = true;
  try {
    await leaguesApi.connectHost(props.slug, lookupResult.value.userId);
    lookupResult.value = null;
    lookupQuery.value = '';
    emit('refresh');
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Failed to connect host.';
  } finally {
    busy.value = false;
  }
}

async function removeHost(userId: string) {
  error.value = '';
  busy.value = true;
  try {
    await leaguesApi.removeHost(props.slug, userId);
    emit('refresh');
  } catch (err) {
    error.value = err instanceof Error ? err.message : 'Failed to remove host.';
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <div class="ms-card text-light p-3 p-md-4">
    <h2 class="h5 mb-3">League Hosts &amp; Invites</h2>

    <div v-if="error" class="alert alert-danger py-2 small">{{ error }}</div>

    <div class="row g-3 mb-4">
      <div class="col-lg-6">
        <label class="form-label small fw-semibold" for="host-invite-email">Generate Host Invite Link</label>
        <div class="input-group input-group-sm">
          <input
            id="host-invite-email"
            v-model="inviteEmail"
            type="email"
            class="form-control bg-black text-light border-secondary"
            placeholder="Optional email label (for your records)"
            :disabled="busy"
          />
          <button type="button" class="btn btn-warning fw-semibold" :disabled="busy" @click="createInvite">
            Create Link
          </button>
        </div>
        <div v-if="latestInviteLink" class="mt-2 p-2 rounded bg-black border border-warning">
          <div class="small text-warning fw-semibold mb-1">One-time invite link (copy now):</div>
          <div class="d-flex gap-2 align-items-center">
            <code class="small text-light text-break flex-grow-1">{{ latestInviteLink }}</code>
            <button type="button" class="btn btn-outline-warning btn-sm" @click="copyLatestLink">
              {{ copied ? 'Copied' : 'Copy' }}
            </button>
          </div>
        </div>
      </div>

      <div class="col-lg-6">
        <label class="form-label small fw-semibold" for="host-lookup-input">Connect Existing Account (Exact Match)</label>
        <div class="input-group input-group-sm">
          <input
            id="host-lookup-input"
            v-model="lookupQuery"
            type="text"
            class="form-control bg-black text-light border-secondary"
            placeholder="Exact username or email"
            :disabled="busy"
            @keyup.enter="lookupHost"
          />
          <button type="button" class="btn btn-outline-light" :disabled="busy" @click="lookupHost">
            Find
          </button>
        </div>
        <div v-if="lookupResult" class="mt-2 d-flex align-items-center justify-content-between p-2 rounded bg-black border border-secondary">
          <span class="small">{{ lookupResult.displayName }}</span>
          <button type="button" class="btn btn-success btn-sm" :disabled="busy" @click="connectFoundHost">
            Add as Host
          </button>
        </div>
      </div>
    </div>

    <h3 class="h6">Authorized Hosts ({{ members.length }})</h3>
    <ul class="list-group list-group-flush mb-3">
      <li
        v-for="m in members"
        :key="m.userId"
        class="list-group-item bg-transparent text-light border-secondary d-flex align-items-center justify-content-between px-0"
      >
        <div>
          <span class="fw-semibold">{{ m.displayName }}</span>
          <span class="badge ms-2" :class="m.role === LeagueMemberRole.Admin ? 'bg-warning text-dark' : 'bg-secondary'">
            {{ m.role === LeagueMemberRole.Admin ? 'Admin' : 'Host' }}
          </span>
        </div>
        <button
          v-if="m.userId !== ownerUserId"
          type="button"
          class="btn btn-outline-danger btn-sm"
          :disabled="busy"
          @click="removeHost(m.userId)"
        >
          Remove
        </button>
      </li>
    </ul>

    <div v-if="invites.length > 0">
      <h3 class="h6">Invite Links ({{ invites.length }})</h3>
      <ul class="list-group list-group-flush">
        <li
          v-for="inv in invites"
          :key="inv.inviteId"
          class="list-group-item bg-transparent text-light border-secondary d-flex align-items-center justify-content-between px-0 small"
        >
          <div>
            <span>{{ inv.email ?? 'Unlabeled link' }}</span>
            <span v-if="inv.acceptedAtUtc" class="badge bg-success ms-2">Accepted</span>
            <span v-else-if="inv.revokedAtUtc" class="badge bg-secondary ms-2">Revoked</span>
            <span v-else class="badge bg-info text-dark ms-2">Pending</span>
          </div>
          <button
            v-if="!inv.acceptedAtUtc && !inv.revokedAtUtc"
            type="button"
            class="btn btn-outline-secondary btn-sm"
            :disabled="busy"
            @click="revokeInvite(inv.inviteId)"
          >
            Revoke
          </button>
        </li>
      </ul>
    </div>
  </div>
</template>
