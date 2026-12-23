import { Component, ChangeDetectionStrategy, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PulseEntry } from '../../../../models/admin.model';
import { SortColumn, SortDir, getSortIcon } from '../../admin-table.util';

@Component({
  selector: 'app-agent-list',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './agent-list.component.html',
})
export class AgentListComponent {
  readonly configs = input.required<PulseEntry[]>();
  readonly sortCol = input.required<SortColumn>();
  readonly sortDir = input.required<SortDir>();
  readonly tabName = input.required<string>();

  readonly sortChange = output<SortColumn>();
  readonly toggleChange = output<{ config: PulseEntry; enabled: boolean }>();
  readonly renameItem = output<PulseEntry>();
  readonly deleteItem = output<PulseEntry>();

  sortIcon(col: SortColumn): string {
    return getSortIcon(this.sortCol(), this.sortDir(), col);
  }
}
