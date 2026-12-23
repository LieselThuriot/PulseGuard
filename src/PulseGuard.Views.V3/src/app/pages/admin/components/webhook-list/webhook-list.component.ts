import { Component, ChangeDetectionStrategy, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WebhookEntry } from '../../../../models/admin.model';
import { SortColumn, SortDir, getSortIcon } from '../../admin-table.util';

@Component({
  selector: 'app-webhook-list',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './webhook-list.component.html',
})
export class WebhookListComponent {
  readonly webhooks = input.required<WebhookEntry[]>();
  readonly sortCol = input.required<SortColumn>();
  readonly sortDir = input.required<SortDir>();
  readonly tabName = input.required<string>();

  readonly sortChange = output<SortColumn>();
  readonly toggleChange = output<{ webhook: WebhookEntry; enabled: boolean }>();
  readonly deleteItem = output<string>();

  sortIcon(col: SortColumn): string {
    return getSortIcon(this.sortCol(), this.sortDir(), col);
  }
}
