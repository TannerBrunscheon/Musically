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
  <div class="ms-card text-ink p-3.5 md:p-4">
    <h2 class="text-lg font-bold mb-3">League Hosts &amp; Invites</h2>

    <div v-if="error" class="ms-alert ms-alert-danger py-2 text-xs mb-3">{{ error }}</div>

    <div class="grid grid-cols-1 lg:grid-cols-2 gap-3 mb-4">
      <div>
        <label class="block text-xs font-semibold mb-1" for="host-invite-email">Generate Host Invite Link</label>
        <div class="flex items-stretch">
          <input
            id="host-invite-email"
            v-model="inviteEmail"
            type="email"
            class="ms-input ms-input-sm rounded-r-none border-r-0 flex-1 min-w-0"
            placeholder="Optional email label (for your records)"
            :disabled="busy"
          />
          <button type="button" class="ms-btn ms-btn-sm ms-btn-accent rounded-l-none shrink-0" :disabled="busy" @click="createInvite">
            Create Link
          </button>
        </div>
        <div v-if="latestInviteLink" class="mt-2 p-2.5 rounded bg-canvas border border-accent">
          <div class="text-xs text-accent font-semibold mb-1">One-time invite link (copy now):</div>
          <div class="flex gap-2 items-center">
            <code class="text-xs font-mono text-ink break-all flex-1">{{ latestInviteLink }}</code>
            <button type="button" class="ms-btn ms-btn-sm ms-btn-outline-accent shrink-0" @click="copyLatestLink">
              {{ copied ? 'Copied' : 'Copy' }}
            </button>
          </div>
        </div>
      </div>

      <div>
        <label class="block text-xs font-semibold mb-1" for="host-lookup-input">Connect Existing Account (Exact Match)</label>
        <div class="flex items-stretch">
          <input
            id="host-lookup-input"
            v-model="lookupQuery"
            type="text"
            class="ms-input ms-input-sm rounded-r-none border-r-0 flex-1 min-w-0"
            placeholder="Exact username or email"
            :disabled="busy"
            @keyup.enter="lookupHost"
          />
          <button type="button" class="ms-btn ms-btn-sm ms-btn-outline-light rounded-l-none shrink-0" :disabled="busy" @click="lookupHost">
            Find
          </button>
        </div>
        <div v-if="lookupResult" class="mt-2 flex items-center justify-between gap-2 p-2 rounded bg-canvas border border-white/15">
          <span class="text-xs">{{ lookupResult.displayName }}</span>
          <button type="button" class="ms-btn ms-btn-sm ms-btn-success" :disabled="busy" @click="connectFoundHost">
            Add as Host
          </button>
        </div>
      </div>
    </div>

    <h3 class="text-sm font-semibold mb-2">Authorized Hosts ({{ members.length }})</h3>
    <ul class="list-none m-0 p-0 divide-y divide-white/10 mb-3">
      <li
        v-for="m in members"
        :key="m.userId"
        class="py-2 flex items-center justify-between gap-2"
      >
        <div class="flex items-center gap-2">
          <span class="font-semibold text-sm">{{ m.displayName }}</span>
          <span class="ms-badge" :class="m.role === LeagueMemberRole.Admin ? 'ms-badge-accent' : 'ms-badge-muted'">
            {{ m.role === LeagueMemberRole.Admin ? 'Admin' : 'Host' }}
          </span>
        </div>
        <button
          v-if="m.userId !== ownerUserId"
          type="button"
          class="ms-btn ms-btn-sm ms-btn-outline-danger"
          :disabled="busy"
          @click="removeHost(m.userId)"
        >
          Remove
        </button>
      </li>
    </ul>

    <div v-if="invites.length > 0">
      <h3 class="text-sm font-semibold mb-2">Invite Links ({{ invites.length }})</h3>
      <ul class="list-none m-0 p-0 divide-y divide-white/10">
        <li
          v-for="inv in invites"
          :key="inv.inviteId"
          class="py-2 flex items-center justify-between gap-2 text-xs"
        >
          <div class="flex items-center gap-2">
            <span>{{ inv.email ?? 'Unlabeled link' }}</span>
            <span v-if="inv.acceptedAtUtc" class="ms-badge ms-badge-success">Accepted</span>
            <span v-else-if="inv.revokedAtUtc" class="ms-badge ms-badge-muted">Revoked</span>
            <span v-else class="ms-badge ms-badge-info">Pending</span>
          </div>
          <button
            v-if="!inv.acceptedAtUtc && !inv.revokedAtUtc"
            type="button"
            class="ms-btn ms-btn-sm ms-btn-ghost"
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
