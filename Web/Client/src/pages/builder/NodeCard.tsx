// A node on the builder canvas (design: builder.html .node).
import { memo } from 'react';
import { Handle, Position } from '@xyflow/react';
import type { Node, NodeProps } from '@xyflow/react';
import { NODE_META } from '../../lib/graph';
import type { CanvasNode } from '../../lib/graph';
import { IconAlert } from '../../components/icons';

export interface NodeCardData extends Record<string, unknown> {
  node: CanvasNode;
  title: string;
  sub?: string;
  chips: string[];
  issues: string[];
  isOutput: boolean;
}

export type FlowNode = Node<NodeCardData, 'qt'>;

function NodeCardImpl({ data, selected }: NodeProps<FlowNode>) {
  const { node, title, sub, chips, issues, isOutput } = data;
  const meta = NODE_META[node.Type];
  const inputs = meta.inputs;

  return (
    <div
      className={`node ${selected ? 'selected' : ''} ${issues.length ? 'has-issue' : ''} ${isOutput ? 'is-output' : ''}`}
    >
      {inputs === 2 ? (
        <>
          <Handle type="target" position={Position.Left} id="in-0" style={{ top: '35%' }} title="Input 1" />
          <span className="handle-label" style={{ top: '35%' }}>1</span>
          <Handle type="target" position={Position.Left} id="in-1" style={{ top: '70%' }} title="Input 2" />
          <span className="handle-label" style={{ top: '70%' }}>2</span>
        </>
      ) : inputs !== 0 ? (
        <Handle type="target" position={Position.Left} id="in" title="Input" />
      ) : null}
      <Handle type="source" position={Position.Right} id="out" title="Output — drag to another node" />

      <div className="node-head">
        <span className={`node-type ${meta.chip}`}>{meta.label}</span>
        {issues.length > 0 && (
          <span className="node-issue" title={issues.join('\n')}>
            <IconAlert />
          </span>
        )}
      </div>
      <div className="node-title" title={title}>
        {title}
      </div>
      {sub ? <div className="node-sub" title={sub}>{sub}</div> : <div style={{ height: 6 }} />}
      <div className="node-body">
        {chips.slice(0, 4).map((c, i) => (
          <span key={i} className="node-chip" title={c}>
            {c}
          </span>
        ))}
      </div>
    </div>
  );
}

export const NodeCard = memo(NodeCardImpl);
