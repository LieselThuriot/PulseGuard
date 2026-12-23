import { Component, ChangeDetectionStrategy, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PulseEntry } from '../../../../models/admin.model';
import { SortColumn, SortDir, getSortIcon } from '../../admin-table.util';

@Component({
  selector: 'app-pulse-list',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './pulse-list.component.html',
})
export class PulseListComponent {
  readonly configs = input.required<PulseEntry[]>();
  readonly sortCol = input.required<SortColumn>();
  readonly sortDir = input.required<SortDir>();
  readonly tabName = input.required<string>();

  readonly sortChange = output<SortColumn>();
  readonly toggleChange = output<{ config: PulseEntry; enabled: boolean }>();
  readonly renameItem = output<PulseEntry>();
  readonly deleteItem = output<string>();

  sortIcon(col: SortColumn): string {
    return getSortIcon(this.sortCol(), this.sortDir(), col);
  }
}
