export type NotificationChannel = "InApp" | "Email";

export interface NotificationDto {
  id: string;
  siteId?: string | null;
  eventType: string;
  severity: string;
  title: string;
  message: string;
  resourceType: string;
  resourceId: string;
  isRead: boolean;
  readAtUtc?: string | null;
  createdAtUtc: string;
}

export interface PagedNotificationResponse {
  items: NotificationDto[];
  totalCount: number;
  unreadCount: number;
  page: number;
  pageSize: number;
}

export interface UnreadNotificationCountResponse {
  unreadCount: number;
}

export interface MarkAllNotificationsReadResponse {
  markedCount: number;
  markedAtUtc: string;
}

export interface NotificationPreferenceDto {
  eventType: string;
  channel: NotificationChannel;
  isEnabled: boolean;
  updatedAtUtc?: string | null;
}

export interface NotificationPreferencesResponse {
  items: NotificationPreferenceDto[];
}

export interface UpdateNotificationPreferenceRequest {
  eventType: string;
  channel: NotificationChannel;
  isEnabled: boolean;
}
